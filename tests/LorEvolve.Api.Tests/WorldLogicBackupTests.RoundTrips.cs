using System.Net.Http.Json;
using System.Text.Json;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.Systems;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>Round trips of rules, machines and machine dismissals, and older files, for <see cref="WorldLogicBackupTests"/>.</summary>
public sealed partial class WorldLogicBackupTests
{
    /// <summary>
    /// The promise to ADR 0033 and ADR 0034: a world rule and its occurrence check travel exactly as they did, and a
    /// restored universe's World Logic is empty when the exported one had none.
    /// </summary>
    [Fact]
    public async Task A_world_rule_and_its_occurrence_check_still_survive_a_round_trip()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlcompat");

        var eventKind = await RuleValidationTestClient.EventKind(client, universe.Id, "Resurrection");
        var method = await RuleValidationTestClient.Method(client, universe.Id, "Rite of Ash");

        var checked_ = await RuleValidationTestClient.CreateCheckedRule(
            client,
            universe.Id,
            "One resurrection per person",
            RuleValidationTestClient.Limit(eventKind.Id, method.Id, 1),
            "By that rite, once.");

        var wordsOnly = await RuleValidationTestClient.CreateCheckedRule(client, universe.Id, "Blink has a cost", null);

        var backup = await Backup(client, universe.Id);
        Assert.Empty(backup.Payload.LoreSystems!);
        Assert.Empty(backup.Payload.SystemRules!);

        var carried = backup.Payload.WorldRules!.Single(rule => rule.Id == checked_.Id);
        Assert.Equal(WorldRuleValidationKind.MaxOccurrencesPerParticipantAndMethod, carried.Validation!.Kind);
        Assert.Equal(1, carried.Validation.MaxOccurrences);
        Assert.Null(backup.Payload.WorldRules!.Single(rule => rule.Id == wordsOnly.Id).Validation);

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "World wlcompat restored");

        var restoredRules = (await client.GetFromJsonAsync<JsonElement>($"/api/universes/{restored.Id}/world-rules"))!;
        var titles = restoredRules.GetProperty("items").EnumerateArray()
            .Select(row => row.GetProperty("title").GetString())
            .ToList();

        Assert.Equal(["Blink has a cost", "One resurrection per person"], titles.Order(StringComparer.Ordinal));

        await WithDb(_factory, async db =>
        {
            // The check came back, with terms of the restored universe rather than the exported one.
            var restoredCheck = await db.WorldRuleValidations
                .IgnoreQueryFilters()
                .Include(validation => validation.WorldRule)
                .Include(validation => validation.EventKindTerm)
                .Include(validation => validation.MethodTerm)
                .SingleAsync(validation => validation.WorldRule!.UniverseId == restored.Id);

            Assert.Equal(1, restoredCheck.MaxOccurrences);
            Assert.Equal("Resurrection", restoredCheck.EventKindTerm!.Name);
            Assert.Equal("Rite of Ash", restoredCheck.MethodTerm!.Name);
            Assert.NotEqual(eventKind.Id, restoredCheck.EventKindTermId);

            // And the restored universe has no World Logic, because the exported one had none.
            Assert.Empty(await db.LoreSystems.Where(system => system.UniverseId == restored.Id).ToListAsync());
            Assert.Empty(await db.SystemRules.Where(rule => rule.UniverseId == restored.Id).ToListAsync());
        });
    }

    /// <summary>
    /// An export of a restore matches the export it was restored from, which is what proves nothing was dropped or
    /// invented on the way through. Ids differ by design, so they are the one thing normalised away.
    /// </summary>
    [Fact]
    public async Task An_export_of_a_restore_says_the_same_thing_as_the_export_it_came_from()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlround");

        var first = await PostJson<SystemRuleDetail>(
            client,
            Rules(universe.Id),
            new SystemRuleRequest("Base", "Words.", null, 1, Parse(PurityAtLeast(2))));

        await PostJson<SystemRuleDetail>(
            client,
            Rules(universe.Id),
            new SystemRuleRequest("Derived", null, null, 1, Parse(Holds(first.Id)), [first.Id]));

        var system = await PostJson<SystemDetail>(client, Systems(universe.Id), new SystemRequest("Logic", "A set."));
        await PutJson<SystemDetail>(client, $"{System(universe.Id, system.Id)}/rules/{first.Id}", new { });

        var before = await Backup(client, universe.Id);
        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "World wlround restored");
        var after = await Backup(client, restored.Id);

        Assert.Equal(
            Shape(before.Payload.LoreSystems!, before.Payload.SystemRules!),
            Shape(after.Payload.LoreSystems!, after.Payload.SystemRules!));
    }

    /// <summary>
    /// A System's machine travels whole (#357, ADR 0073): its binding, its states with their ids and positions, its
    /// transitions in order, and a guard that names the restored rule rather than the exported one.
    /// </summary>
    [Fact]
    public async Task A_backup_and_restore_keep_a_machine_with_its_guard_translated()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmachinebackup");
        var (rule, system, machine) = await WithMachine(client, universe.Id);

        var backup = await Backup(client, universe.Id);
        var carried = Assert.Single(backup.Payload.LoreSystems!).Machine!;
        Assert.Equal("member", carried.SubjectType);
        Assert.Equal("rank", carried.Attribute);
        Assert.Equal(machine.States.Select(state => state.Id), carried.States.Select(state => state.Id));
        Assert.Equal(rule.Id, Assert.Single(carried.Transitions).GuardRuleId);

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "World wlmachinebackup restored");
        var restoredSystem = (await client.GetFromJsonAsync<WorldLogicPage<SystemSummary>>(Systems(restored.Id)))!.Items.Single();
        var restoredRule = (await client.GetFromJsonAsync<WorldLogicPage<SystemRuleSummary>>(Rules(restored.Id)))!.Items.Single();
        var read = (await client.GetFromJsonAsync<SystemMachineDetail>($"{System(restored.Id, restoredSystem.Id)}/machine"))!;

        Assert.NotEqual(system.Id, restoredSystem.Id);
        Assert.Equal(machine.Binding, read.Binding);
        Assert.Equal(machine.States, read.States);

        var transition = Assert.Single(read.Transitions);
        Assert.Equal(machine.Transitions[0] with { GuardRuleId = restoredRule.Id }, transition);
        Assert.NotEqual(rule.Id, restoredRule.Id);
    }

    /// <summary>A file written before machines existed restores its Systems with none, whatever it carries.</summary>
    [Fact]
    public async Task An_older_backup_restores_with_no_machine()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmachineold");
        await WithMachine(client, universe.Id);

        var older = Rewrite(await RawArchive(client, universe.Id), root => root["formatVersion"] = 56);
        var restored = await RestoreArchive(client, older, "World wlmachineold restored");

        var restoredSystem = (await client.GetFromJsonAsync<WorldLogicPage<SystemSummary>>(Systems(restored.Id)))!.Items.Single();
        var read = (await client.GetFromJsonAsync<SystemMachineDetail>($"{System(restored.Id, restoredSystem.Id)}/machine"))!;

        Assert.Null(read.Binding);
        Assert.Empty(read.States);
        Assert.Empty(read.Transitions);
    }

    /// <summary>
    /// A dismissed machine finding is carried as what its fingerprint was taken over (#360), and the restore takes
    /// the fingerprint again from the restored System and entry: the sweep then matches its own finding to the
    /// dismissal rather than opening a second one beside it.
    /// </summary>
    [Fact]
    public async Task A_dismissed_machine_finding_survives_backup_and_restore()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmfbackup");
        var (system, entry) = await WithDismissedMachineFinding(client, universe.Id);

        var carried = Assert.Single((await Backup(client, universe.Id)).Payload.DismissedMachineFindings!);
        Assert.Equal(system, carried.SystemId);
        Assert.Equal(MachineCheck.UndeclaredState, carried.Check);
        Assert.Null(carried.StateId);
        Assert.Equal(entry, carried.SubjectId);
        Assert.Equal("grandmaster", carried.Value);
        Assert.Equal(WorldLogicFindingOutcome.Violation, carried.Outcome);

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "World wlmfbackup restored");
        var restoredSystem = (await client.GetFromJsonAsync<WorldLogicPage<SystemSummary>>(Systems(restored.Id)))!.Items.Single();

        var row = Assert.Single(await Findings(client, restored.Id));
        Assert.Equal("dismissed", row.Status);
        Assert.Null(row.RuleId);
        Assert.Equal(restoredSystem.Id, row.Machine!.SystemId);
        Assert.NotEqual(entry, row.Machine.SubjectId);
        Assert.Equal("Ilsa", row.Machine.SubjectName);
        await AssertInvariant(restored.Id);

        var sweep = await Sweep(client, restored.Id);
        Assert.Equal(0, sweep.Created);
        Assert.Equal(1, sweep.Persisted);
        Assert.Equal("dismissed", Assert.Single(await Findings(client, restored.Id)).Status);
    }

    /// <summary>A file written before machine dismissals existed restores with none, and the next sweep finds it open.</summary>
    [Fact]
    public async Task A_version_58_file_restores_with_no_machine_dismissals()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmfbackupold");
        await WithDismissedMachineFinding(client, universe.Id);

        var older = Downgrade(await RawArchive(client, universe.Id), 58);
        var restored = await RestoreArchive(client, older, "World wlmfbackupold restored");

        Assert.Empty(await Findings(client, restored.Id));
        Assert.Equal(1, (await Sweep(client, restored.Id)).Created);
        Assert.Equal("open", Assert.Single(await Findings(client, restored.Id)).Status);
        await AssertInvariant(restored.Id);
    }
}

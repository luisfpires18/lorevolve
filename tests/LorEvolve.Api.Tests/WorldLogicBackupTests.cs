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

/// <summary>
/// A universe backup carries its World Logic, and a restore puts it back (#150, ADR 0072, ADR 0032).
///
/// <para>The part that would be silently wrong is the ids inside a condition. A restore gives every record a new id,
/// so a condition carried through unchanged would name rows that are not in the restored universe: the rule would
/// still be there, still look right, and quietly mean nothing. These tests write a condition that names a rule and a
/// subject by id, send the world through an export and a restore, and assert the stored text came back pointing at
/// the restored rows.</para>
///
/// <para>The other part is the promise that nothing of ADR 0033 or ADR 0034 changed: a world rule and its occurrence
/// check have to survive a round trip exactly as they did before World Logic existed.</para>
/// </summary>
public sealed partial class WorldLogicBackupTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task The_format_is_at_the_world_logic_version()
    {
        Assert.Equal(65, UniverseBackup.CurrentVersion);
        Assert.Equal(UniverseBackup.CurrentVersion, LorEvolve.Api.Features.Restore.BackupFormatSupport.MaxVersion);
    }

    [Fact]
    public async Task A_backup_carries_every_system_rule_link_dependency_and_saved_state()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlbackup");

        var baseRule = await PostJson<SystemRuleDetail>(
            client,
            Rules(universe.Id),
            new SystemRuleRequest("Base", "The floor.", null, 1, Parse(PurityAtLeast(2))));

        var derived = await PostJson<SystemRuleDetail>(
            client,
            Rules(universe.Id),
            new SystemRuleRequest("Derived", "Depends on the floor.", null, 1, Parse(Holds(baseRule.Id)), [baseRule.Id]));

        // A second version of the base rule, so it has a saved state with a different condition.
        await PutJson<SystemRuleDetail>(
            client,
            Rule(universe.Id, baseRule.Id),
            new SystemRuleRequest("Base", "The floor.", null, 1, Parse(PurityAtLeast(3)), null, baseRule.Version));

        var system = await PostJson<SystemDetail>(client, Systems(universe.Id), new SystemRequest("Runeforging", "Metal."));
        await PutJson<SystemDetail>(client, $"{System(universe.Id, system.Id)}/rules/{derived.Id}?sortOrder=0", new { });
        await PutJson<SystemDetail>(client, $"{System(universe.Id, system.Id)}/rules/{baseRule.Id}?sortOrder=1", new { });

        // A rule no System references is still carried: it is a definition in its own right.
        var loose = await PostJson<SystemRuleDetail>(client, Rules(universe.Id), new SystemRuleRequest("Loose", null));

        var backup = await Backup(client, universe.Id);
        var payload = backup.Payload;

        Assert.Equal(65, backup.FormatVersion);

        var carriedSystem = Assert.Single(payload.LoreSystems!);
        Assert.Equal("Runeforging", carriedSystem.Name);
        Assert.Equal(WorldLogicScope.Universe, carriedSystem.Scope);
        Assert.Null(carriedSystem.ProjectId);
        Assert.Equal([derived.Id, baseRule.Id], carriedSystem.RuleIds);
        Assert.Single(carriedSystem.Revisions);

        var rules = payload.SystemRules!;
        Assert.Equal(["Base", "Derived", "Loose"], rules.Select(rule => rule.Title));

        var carriedBase = rules.Single(rule => rule.Title == "Base");
        Assert.Equal(1, carriedBase.SchemaVersion);
        Assert.Contains("\"literal\":3", carriedBase.Condition!, StringComparison.Ordinal);
        Assert.Equal([1, 2], carriedBase.Revisions.Select(revision => revision.Version));
        Assert.Contains("\"literal\":2", carriedBase.Revisions[0].Condition!, StringComparison.Ordinal);

        var carriedDerived = rules.Single(rule => rule.Title == "Derived");
        Assert.Equal([baseRule.Id], carriedDerived.DependsOn);
        Assert.Contains(baseRule.Id.ToString(), carriedDerived.Condition!, StringComparison.OrdinalIgnoreCase);

        var carriedLoose = rules.Single(rule => rule.Id == loose.Id);
        Assert.Null(carriedLoose.Condition);
        Assert.Null(carriedLoose.SchemaVersion);
        Assert.Empty(carriedLoose.DependsOn);
    }

    /// <summary>
    /// The one that matters: a restored condition names the restored universe's rows, not the exported universe's.
    /// </summary>
    [Fact]
    public async Task A_restore_translates_every_id_inside_a_condition()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlrestore");
        var subject = await CreateEntity(client, universe.Id, "Ember Vale");

        var baseRule = await PostJson<SystemRuleDetail>(client, Rules(universe.Id), new SystemRuleRequest("Base", null));

        // A condition that names both a rule and an entry by id, which are the two kinds of reference a restore has
        // to translate.
        var condition = "{\"kind\":\"all\",\"of\":["
                        + Holds(baseRule.Id)
                        + ",{\"kind\":\"compare\",\"left\":{\"attribute\":\"purity\",\"of\":{\"subject\":\""
                        + subject
                        + "\"}},\"op\":\"gte\",\"right\":{\"literal\":1,\"type\":\"number\"}}]}";

        var derived = await PostJson<SystemRuleDetail>(
            client,
            Rules(universe.Id),
            new SystemRuleRequest("Derived", null, null, 1, Parse(condition), [baseRule.Id]));

        var system = await PostJson<SystemDetail>(client, Systems(universe.Id), new SystemRequest("Logic", null));
        await PutJson<SystemDetail>(client, $"{System(universe.Id, system.Id)}/rules/{derived.Id}", new { });

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "World wlrestore restored");

        Assert.NotEqual(universe.Id, restored.Id);

        var restoredRules = (await client.GetFromJsonAsync<WorldLogicPage<SystemRuleSummary>>(Rules(restored.Id)))!;
        Assert.Equal(2, restoredRules.TotalCount);

        var restoredBase = restoredRules.Items.Single(rule => rule.Title == "Base");
        var restoredDerived = (await client.GetFromJsonAsync<SystemRuleDetail>(
            Rule(restored.Id, restoredRules.Items.Single(rule => rule.Title == "Derived").Id)))!;

        // New ids throughout, and the declared dependency points at the restored base rule.
        Assert.NotEqual(baseRule.Id, restoredBase.Id);
        Assert.NotEqual(derived.Id, restoredDerived.Id);
        Assert.Equal([restoredBase.Id], restoredDerived.DependsOn);

        var text = restoredDerived.Condition!.Value.GetRawText();
        Assert.Contains(restoredBase.Id.ToString(), text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(baseRule.Id.ToString(), text, StringComparison.OrdinalIgnoreCase);

        // The entry the condition names is the restored entry, and the old entry's id is gone from the tree.
        var restoredSubject = await WithEntityNamed(restored.Id, "Ember Vale");
        Assert.NotEqual(subject, restoredSubject);
        Assert.Contains(restoredSubject.ToString(), text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(subject.ToString(), text, StringComparison.OrdinalIgnoreCase);

        // The System came back with its link, pointing at the restored rule.
        var restoredSystem = (await client.GetFromJsonAsync<WorldLogicPage<SystemSummary>>(Systems(restored.Id)))!;
        var detail = (await client.GetFromJsonAsync<SystemDetail>(System(restored.Id, restoredSystem.Items[0].Id)))!;
        Assert.Equal([restoredDerived.Id], detail.Rules.Select(rule => rule.Id));
    }

    /// <summary>A rule, a System, and a two-state machine on it whose one transition the rule guards.</summary>
    private static async Task<(SystemRuleDetail Rule, SystemDetail System, SystemMachineDetail Machine)> WithMachine(
        HttpClient client,
        Guid universeId)
    {
        var rule = await PostJson<SystemRuleDetail>(client, Rules(universeId), new SystemRuleRequest("Masterwork", null));
        var system = await PostJson<SystemDetail>(client, Systems(universeId), new SystemRequest("Rank", null));
        var novice = Guid.NewGuid();
        var master = Guid.NewGuid();

        var machine = await PutJson<SystemMachineDetail>(
            client,
            $"{System(universeId, system.Id)}/machine",
            new SystemMachineRequest(
                1,
                new SystemMachineBinding("member", "rank"),
                [new(novice, "Novice", "novice", true, 0, 0), new(master, "Master", "master", false, 320.5, -40)],
                [new(Guid.NewGuid(), novice, master, "Raised", rule.Id)],
                system.Version));

        return (rule, system, machine);
    }

    /// <summary>
    /// Everything the two sides must agree on, with every id left out: ids are new after a restore by design, and
    /// comparing the shape is what catches a dropped link, a lost revision or a condition that came back changed.
    /// </summary>
    private static string Shape(
        IReadOnlyList<BackupLoreSystem> systems,
        IReadOnlyList<BackupSystemRule> rules)
    {
        var titles = rules.ToDictionary(rule => rule.Id, rule => rule.Title);

        var systemShape = systems.Select(system => new
        {
            system.Name,
            system.Summary,
            system.Scope,
            system.Version,
            Rules = system.RuleIds.Select(id => titles[id]).ToList(),
            Revisions = system.Revisions.Select(revision => new { revision.Version, revision.Title, revision.Body }).ToList(),
        });

        var ruleShape = rules.Select(rule => new
        {
            rule.Title,
            rule.Description,
            rule.Scope,
            rule.SchemaVersion,
            rule.Version,
            DependsOn = rule.DependsOn.Select(id => titles[id]).Order(StringComparer.Ordinal).ToList(),

            // The condition's own ids are translated on restore, so what is compared is its shape with every GUID
            // blanked out: the tree, the operators and the literals have to be identical.
            Condition = Blank(rule.Condition),
            Revisions = rule.Revisions
                .Select(revision => new { revision.Version, revision.Title, revision.Body, Condition = Blank(revision.Condition) })
                .ToList(),
        });

        return JsonSerializer.Serialize(new { Systems = systemShape, Rules = ruleShape });
    }

    private static string? Blank(string? condition) =>
        condition is null
            ? null
            : global::System.Text.RegularExpressions.Regex.Replace(
                condition,
                "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
                "(id)");

    private async Task<Guid> WithEntityNamed(Guid universeId, string name)
    {
        var found = Guid.Empty;
        await WithDb(_factory, async db =>
        {
            found = await db.Entities
                .Where(entity => entity.UniverseId == universeId && entity.Name == name)
                .Select(entity => entity.Id)
                .SingleAsync();
        });

        return found;
    }

    private static string Systems(Guid universeId) => $"/api/universes/{universeId}/systems";

    private static string System(Guid universeId, Guid systemId) => $"{Systems(universeId)}/{systemId}";

    private static string Rules(Guid universeId) => $"/api/universes/{universeId}/system-rules";

    private static string Rule(Guid universeId, Guid ruleId) => $"{Rules(universeId)}/{ruleId}";

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Holds(Guid ruleId) => $"{{\"kind\":\"ruleHolds\",\"ruleId\":\"{ruleId}\"}}";

    private static string PurityAtLeast(int floor) =>
        "{\"kind\":\"compare\",\"left\":{\"attribute\":\"purity\",\"of\":{\"subject\":\"self\"}},"
        + $"\"op\":\"gte\",\"right\":{{\"literal\":{floor},\"type\":\"number\"}}}}";
}

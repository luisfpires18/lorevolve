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

/// <summary>The dismissed-finding helpers and the machine guard checks of a restore, for <see cref="WorldLogicBackupTests"/>.</summary>
public sealed partial class WorldLogicBackupTests
{
    /// <summary>
    /// A System whose machine binds Character.rank with one initial state, an entry holding a value that is no state,
    /// and the one finding that produces, dismissed.
    /// </summary>
    private static async Task<(Guid System, Guid Entry)> WithDismissedMachineFinding(HttpClient client, Guid universeId)
    {
        var types = (await client.GetFromJsonAsync<List<EntityTypeResponse>>($"/api/universes/{universeId}/entity-types"))!;
        var type = types.First(candidate => candidate.Name == "Character").Id;
        var rank = (await AiChangeTestClient.Field(client, universeId, type,
            new FieldDefinitionRequest("rank", EntityFieldKind.ShortText, false, null, null, null))).Id;
        var entry = await PostJson<EntityDetail>(client, $"/api/universes/{universeId}/entities", new EntityRequest(
            type, "Ilsa", null, CanonStatus.Canon, null, null, [new FieldValueInput(rank, "grandmaster", null, null, null, null, null)]));

        var system = await PostJson<SystemDetail>(client, Systems(universeId), new SystemRequest("Rank", null));
        await PutJson<SystemMachineDetail>(client, $"{System(universeId, system.Id)}/machine", new SystemMachineRequest(
            1, new SystemMachineBinding("Character", "rank"), [new(Guid.NewGuid(), "Novice", "novice", true, 0, 0)], [], system.Version));

        Assert.Equal(1, (await Sweep(client, universeId)).Created);
        var finding = Assert.Single(await Findings(client, universeId));
        (await client.PostAsJsonAsync(
            $"/api/universes/{universeId}/world-logic/findings/{finding.Id}/dismiss",
            new WorldLogicFindingDecisionRequest("A title, not a rank.")))
            .EnsureSuccessStatusCode();

        return (system.Id, entry.Id);
    }

    private static async Task<WorldLogicSweepResponse> Sweep(HttpClient client, Guid universeId)
    {
        var response = await client.PostAsync($"/api/universes/{universeId}/world-logic/findings/evaluate", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorldLogicSweepResponse>())!;
    }

    private static async Task<IReadOnlyList<WorldLogicFindingRow>> Findings(HttpClient client, Guid universeId) =>
        (await client.GetFromJsonAsync<WorldLogicPage<WorldLogicFindingRow>>(
            $"/api/universes/{universeId}/world-logic/findings"))!.Items;

    /// <summary>Every finding of the universe names a rule or a machine, never both and never neither.</summary>
    private async Task AssertInvariant(Guid universeId) =>
        await WithDb(_factory, async db =>
            Assert.Equal(0, await db.WorldLogicFindings
                .Where(finding => finding.UniverseId == universeId)
                .CountAsync(finding => (finding.RuleId == null) == (finding.Machine == null))));

    /// <summary>
    /// A file is held to the scope rule a save is: a universe System's machine cannot be guarded by a project's rule,
    /// however the file came to say so.
    /// </summary>
    [Fact]
    public async Task A_backup_whose_machine_names_a_guard_from_another_project_is_refused()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmachinescope");
        await WithMachine(client, universe.Id);

        var project = (await PostJson<ProjectDetail>(
            client,
            "/api/projects",
            new ProjectRequest("Side", ProjectKind.Game, ProjectLifecycle.Planning, null, null, universe.Id, null))).Id;
        var foreign = await PostJson<SystemRuleDetail>(client, Rules(universe.Id), new SystemRuleRequest("Local", null, project));

        var crafted = Rewrite(
            await RawArchive(client, universe.Id),
            root => Payload(root)["loreSystems"]![0]!["machine"]!["transitions"]![0]!["guardRuleId"] = foreign.Id);

        var refusal = await Refused(await Validate(client, crafted));
        Assert.Contains(refusal.Issues, issue => issue.Message.Contains("a guard from another project", StringComparison.Ordinal));
    }

    /// <summary>
    /// The other half of the scope rule: a universe rule may guard a project System's machine, in a file as in a save.
    /// </summary>
    [Fact]
    public async Task A_backup_whose_project_machine_is_guarded_by_a_universe_rule_is_accepted()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "wlmachineshared");

        var project = (await PostJson<ProjectDetail>(
            client,
            "/api/projects",
            new ProjectRequest("Side", ProjectKind.Game, ProjectLifecycle.Planning, null, null, universe.Id, null))).Id;
        var shared = await PostJson<SystemRuleDetail>(client, Rules(universe.Id), new SystemRuleRequest("Shared", null));
        var system = await PostJson<SystemDetail>(client, Systems(universe.Id), new SystemRequest("Local", null, project));
        var from = Guid.NewGuid();
        var to = Guid.NewGuid();

        await PutJson<SystemMachineDetail>(
            client,
            $"{System(universe.Id, system.Id)}/machine",
            new SystemMachineRequest(
                1,
                new SystemMachineBinding("member", "rank"),
                [new(from, "Novice", "novice", true, 0, 0), new(to, "Master", "master", false, 320, 0)],
                [new(Guid.NewGuid(), from, to, "Raised", shared.Id)],
                system.Version));

        await Validated(client, await RawArchive(client, universe.Id));
    }
}

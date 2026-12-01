using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using static LorEvolve.Api.Tests.ProjectEntityImportTests;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>What "Import lore entry" answers when little or nothing matches: the lists the author is told about (Issue #620).</summary>
public sealed class ProjectEntityImportOutcomeTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_lore_entry_with_no_values_imports_nothing_and_changes_nothing()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "importempty");
        var project = await ProjectEntityTests.NewProject(client, universe.Id, "Hollow Season");
        var type = await ProjectEntityTests.NewType(client, project.Id, "Hero");
        var notes = await GameField(client, project.Id, type.Id, new("Notes", EntityFieldKind.ShortText));
        var entry = await ProjectEntityTests.NewEntry(client, project.Id, type.Id, "Aria in the game");
        var lore = await CreateEntity(client, universe.Id, "Aria");

        var result = await Import(client, project.Id, entry.Id, lore, entry.Version);

        Assert.Empty(result.Imported);
        Assert.Empty(result.Skipped);
        Assert.Equal("Aria in the game", result.Entity!.Name);
        Assert.DoesNotContain(result.Entity.Fields, value => value.FieldDefinitionId == notes.Id);
    }

    [Fact]
    public async Task A_partly_matching_multi_select_imports_the_matches_and_names_the_rest()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "importpartly");
        var loreType = await LoreType(client, universe.Id, "Game");
        var loreField = await LoreField(
            client, universe.Id, loreType.Id, new("Supported players", EntityFieldKind.MultiSelect, false, null, null, ["2", "9"]));
        var lore = await LoreEntry(
            client, universe.Id, loreType.Id, "Ember Cup", [Options(loreField, "2", "9")]);

        var project = await ProjectEntityTests.NewProject(client, universe.Id, "Hollow Season");
        var type = await ProjectEntityTests.NewType(client, project.Id, "Game");
        var field = await GameField(
            client, project.Id, type.Id, new("Supported players", EntityFieldKind.MultiSelect, null, ["2", "3", "4", "5", "6", "7", "8"]));
        var entry = await ProjectEntityTests.NewEntry(client, project.Id, type.Id, "Ember Cup in the game");

        var result = await Import(client, project.Id, entry.Id, lore.Id, entry.Version);

        Assert.Equal(["Supported players"], result.Imported);
        Assert.Equal(["Supported players (9)"], result.Skipped);
        Assert.Equal(["2"], Value(result.Entity!, field).OptionValues);
    }

    [Fact]
    public async Task A_select_with_no_matching_option_is_skipped_and_keeps_the_entry_value()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "importnomatch");
        var loreType = await LoreType(client, universe.Id, "Hero");
        var loreField = await LoreField(
            client, universe.Id, loreType.Id, new("Rank", EntityFieldKind.Select, false, null, null, ["Legend"]));
        var lore = await LoreEntry(client, universe.Id, loreType.Id, "Aria", [Options(loreField, "Legend")]);

        var project = await ProjectEntityTests.NewProject(client, universe.Id, "Hollow Season");
        var type = await ProjectEntityTests.NewType(client, project.Id, "Hero");
        var field = await GameField(client, project.Id, type.Id, new("Rank", EntityFieldKind.Select, null, ["Novice", "Master"]));
        var entry = await ProjectEntityTests.NewEntry(client, project.Id, type.Id, "Aria in the game");

        var set = await client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/entities/{entry.Id}",
            new ProjectEntityRequest(
                type.Id, entry.Name, null, null, [Options(field, "Master")], entry.Version));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var current = (await set.Content.ReadFromJsonAsync<EntityDetail>())!;

        var result = await Import(client, project.Id, entry.Id, lore.Id, current.Version);

        Assert.Empty(result.Imported);
        Assert.Equal(["Rank (Legend)"], result.Skipped);
        Assert.Equal(["Master"], Value(result.Entity!, field).OptionValues);
    }

    [Fact]
    public async Task A_field_of_another_kind_with_the_same_name_is_skipped_and_named()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "importkind");
        var loreType = await LoreType(client, universe.Id, "Hero");
        var loreField = await LoreField(
            client, universe.Id, loreType.Id, new("Level", EntityFieldKind.ShortText, false, null, null, null));
        var lore = await LoreEntry(client, universe.Id, loreType.Id, "Aria", [Text(loreField.Id, "ten")]);

        var project = await ProjectEntityTests.NewProject(client, universe.Id, "Hollow Season");
        var type = await ProjectEntityTests.NewType(client, project.Id, "Hero");
        await GameField(client, project.Id, type.Id, new("Level", EntityFieldKind.Number));
        var entry = await ProjectEntityTests.NewEntry(client, project.Id, type.Id, "Aria in the game");

        var result = await Import(client, project.Id, entry.Id, lore.Id, entry.Version);

        Assert.Empty(result.Imported);
        Assert.Equal(["Level"], result.Skipped);
    }

    private static FieldValueInput Options(FieldValueRef field, params string[] values) =>
        new(field.Id, null, null, null, null,
            [.. values.Select(text => field.Options.First(option => option.Value == text).Id)], null);

    private static async Task<ImportLoreResult> Import(HttpClient client, Guid projectId, Guid entryId, Guid loreId, int version)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/entities/{entryId}/import-lore", new ImportLoreRequest(loreId, version));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportLoreResult>())!;
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Trash;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Deleting a type whose entries are all in the Trash (#610, child #639), in Lore and in a project: the type is
/// tombstoned with everything its entries hold, and what only the Trash still needs from it refuses the delete with
/// <c>entity_type_trash_blocked</c> instead of orphaning a deleted type or losing values no recovery could move.
/// </summary>
public sealed partial class TypeDeleteTrashTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_lore_type_with_only_trashed_entries_is_tombstoned_with_every_value_kept()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtlore");
        var u = $"/api/universes/{universe.Id}";
        var ship = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Ship", null, null, null, null));
        var hull = await AddField(client, u, ship, new FieldDefinitionRequest("Hull", EntityFieldKind.ShortText, false, 0, null, null));
        var entry = await PostId(client, $"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, ["Little bird"], null,
            [new FieldValueInput(hull, "Oak", null, null, null, null, null)]));
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{u}/entity-types/{ship}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{u}/entity-types/{ship}")).StatusCode);

        var row = (await client.GetFromJsonAsync<TrashPage>($"{u}/trash"))!.Items.Single();
        Assert.Equal((TrashRestoreBlock.TypeDeleted, "Ship"), (row.BlockedBy, row.EntityTypeName));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        Assert.Equal("Ship", (await db.EntityTypeTombstones.SingleAsync(tombstone => tombstone.EntityTypeId == ship)).OriginalName);
        Assert.Equal("Oak", (await db.EntityFieldValues.SingleAsync(value => value.EntityId == entry)).TextValue);
        Assert.True(await db.EntityAliases.AnyAsync(alias => alias.EntityId == entry));
        Assert.True(await db.EntityFieldDefinitions.AnyAsync(field => field.Id == hull));
    }

    [Fact]
    public async Task A_live_link_field_still_refuses_and_a_deleted_type_s_link_field_is_trash_blocked()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtlink");
        var u = $"/api/universes/{universe.Id}";
        var port = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Port", null, null, null, null));
        var ship = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Ship", null, null, null, null));
        await AddField(client, u, ship, new FieldDefinitionRequest("Home", EntityFieldKind.EntityReference, false, 0, null, null, TargetEntityTypeId: port));

        await AssertCode(await client.DeleteAsync($"{u}/entity-types/{port}"), EntityTypeEndpoints.TypeTargetedCode);

        var entry = await PostId(client, $"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null, null));
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{u}/entity-types/{ship}")).StatusCode);

        // Ship is deleted but its link field still names Port: removing Port would break that key.
        await AssertCode(await client.DeleteAsync($"{u}/entity-types/{port}"), EntityTypeTombstones.TrashBlockedCode);

        // Erasing the last entry purges the deleted type, and Port is free.
        (await client.DeleteAsync($"{u}/trash/{entry}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{u}/entity-types/{port}")).StatusCode);
    }

    [Fact]
    public async Task A_parent_whose_nested_type_was_deleted_with_entries_in_the_Trash_is_trash_blocked()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtnest");
        var u = $"/api/universes/{universe.Id}";
        var runes = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Runes", null, null, null, null));
        var metal = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Metal", null, null, null, null, Parent: new EntityTypeParentChoice(runes)));
        var entry = await PostId(client, $"{u}/entities", new EntityRequest(metal, "Iron rune", null, CanonStatus.Draft, null, null, null));
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{u}/entity-types/{metal}")).StatusCode);

        await AssertCode(await client.DeleteAsync($"{u}/entity-types/{runes}"), EntityTypeTombstones.TrashBlockedCode);

        (await client.DeleteAsync($"{u}/trash/{entry}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{u}/entity-types/{runes}")).StatusCode);
    }

    [Fact]
    public async Task A_trashed_entry_holding_an_archived_field_s_value_keeps_its_type()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtarch");
        var u = $"/api/universes/{universe.Id}";
        var ship = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Ship", null, null, null, null));
        var hull = await AddField(client, u, ship, new FieldDefinitionRequest("Hull", EntityFieldKind.ShortText, false, 0, null, null));
        var entry = await PostId(client, $"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null,
            [new FieldValueInput(hull, "Oak", null, null, null, null, null)]));
        (await client.PostAsync($"{u}/entity-types/{ship}/fields/{hull}/archive", null)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();

        var refused = await client.DeleteAsync($"{u}/entity-types/{ship}");
        var problem = await AssertCode(refused, EntityTypeTombstones.TrashBlockedCode);
        Assert.Equal(1, problem.GetProperty("entryCount").GetInt32());
        Assert.Contains((await client.GetFromJsonAsync<List<EntityTypeResponse>>($"{u}/entity-types"))!, type => type.Id == ship);
    }

    [Fact]
    public async Task A_project_type_refuses_a_live_entry_and_is_tombstoned_once_its_entries_are_in_the_Trash()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtproj");
        var project = await PostId(client, "/api/projects", new ProjectRequest("Saga", ProjectKind.Game, ProjectLifecycle.Planning, null, null, universe.Id, null));
        var p = $"/api/projects/{project}";
        var unit = await PostId(client, $"{p}/entity-types", new ProjectEntityTypeRequest("Unit", null, null, null));
        var scout = await PostId(client, $"{p}/entity-types", new ProjectEntityTypeRequest("Scout", null, null, null, unit));
        var entry = await PostId(client, $"{p}/entities", new ProjectEntityRequest(scout, "Pathfinder", null));

        await AssertCode(await client.DeleteAsync($"{p}/entity-types/{scout}"), ProjectEntityTypeEndpoints.TypeInUseCode);

        (await client.DeleteAsync($"{p}/entities/{entry}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{p}/entity-types/{scout}")).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<List<ProjectEntityTypeResponse>>($"{p}/entity-types"))!, type => type.Id == scout);

        var row = (await client.GetFromJsonAsync<TrashPage>($"/api/universes/{universe.Id}/trash"))!.Items.Single(item => item.Id == entry);
        Assert.Equal((TrashRestoreBlock.TypeDeleted, "Scout"), (row.BlockedBy, row.EntityTypeName));

        // Its deleted nested type keeps the parent while the Trash holds the entry.
        await AssertCode(await client.DeleteAsync($"{p}/entity-types/{unit}"), EntityTypeTombstones.TrashBlockedCode);
    }

    private static async Task<Guid> PostId(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddField(HttpClient client, string u, Guid type, FieldDefinitionRequest request) =>
        (await (await client.PostAsJsonAsync($"{u}/entity-types/{type}/fields", request)).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<EntityTypeResponse>())!.Fields.Single(field => field.Name == request.Name).Id;

    private static async Task<JsonElement> AssertCode(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }
}

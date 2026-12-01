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
/// Entries of a deleted type in the Trash (#610, child #638): the type is tombstoned by <see cref="TombstoneAsync"/> here,
/// since the delete routes switch to tombstoning in #639. Hidden everywhere, listed in the Trash under its own name,
/// refused by the plain restore, and recovered into a live type of the entry's own scope by explicit mapping.
/// </summary>
public sealed class TrashTypeRecoveryTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_tombstoned_type_is_hidden_its_entry_is_listed_and_the_plain_restore_refuses_it()
    {
        var w = await LoreWorld("tombhide");

        var types = (await w.Client.GetFromJsonAsync<List<EntityTypeResponse>>($"{w.U}/entity-types"))!;
        Assert.DoesNotContain(types, type => type.Id == w.Ship);

        var row = (await w.Client.GetFromJsonAsync<TrashPage>($"{w.U}/trash"))!.Items.Single(item => item.Id == w.Entry);
        Assert.Equal(TrashRestoreBlock.TypeDeleted, row.BlockedBy);
        Assert.Equal("Ship", row.EntityTypeName);

        var refused = await w.Client.PostAsync($"{w.U}/trash/{w.Entry}/restore", null);
        await AssertCode(refused, HttpStatusCode.Conflict, TrashTypeRecovery.TypeDeletedCode);
        Assert.True(await StillTrashedWithValuesAsync(w.Entry, 2));

        // An entry naming the deleted type is refused as if it did not exist, and its name is free again.
        var create = await w.Client.PostAsJsonAsync($"{w.U}/entities", new EntityRequest(w.Ship, "Ghost", null, CanonStatus.Draft, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        (await w.Client.PostAsJsonAsync($"{w.U}/entity-types", new EntityTypeRequest("Ship", null, null, null, null))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Create_another_type_copies_the_fields_and_the_restore_maps_every_value_and_purges_the_tombstone()
    {
        var w = await LoreWorld("tombcopy");

        var preview = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{w.Entry}/type-recovery"))!;
        Assert.Equal("Ship", preview.OriginalTypeName);
        Assert.Null(preview.Scope.ProjectId);
        Assert.Equal(["Hull", "Rig"], preview.SourceFields.Select(field => field.Name));
        Assert.Equal(["Brig"], preview.SourceFields.Single(field => field.Name == "Rig").OptionTexts);
        Assert.DoesNotContain(preview.EligibleTypes, type => type.Id == w.Ship || type.Id == w.ProjectType);

        var made = await w.Client.PostAsJsonAsync($"{w.U}/trash/{w.Entry}/type-recovery/type", new TrashRecoveryTypeRequest(null));
        made.EnsureSuccessStatusCode();
        var created = (await made.Content.ReadFromJsonAsync<TrashRecoveryTypeCreated>())!;
        Assert.Equal("Ship", created.Name);

        var target = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{w.Entry}/type-recovery?entityTypeId={created.Id}"))!.Target!;
        Assert.Equal(2, target.Suggested.Count);
        Assert.Empty(target.RequiredUnmapped);

        var restored = await w.Client.PostAsJsonAsync(
            $"{w.U}/trash/{w.Entry}/type-recovery/restore", new TrashRecoveryRestoreRequest(created.Id, target.Suggested));
        Assert.True(restored.IsSuccessStatusCode, await restored.Content.ReadAsStringAsync());
        var body = (await restored.Content.ReadFromJsonAsync<TrashRecoveryRestored>())!;
        Assert.Equal(created.Id, body.Entry.EntityTypeId);
        Assert.Equal(["Oak", null], body.Entry.Fields.OrderBy(field => field.Name).Select(field => field.Text));
        Assert.Single(body.Entry.Fields.Single(field => field.Name == "Rig").OptionIds);
        Assert.Empty(body.DiscardedValues);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        Assert.False(await db.EntityTypes.IgnoreQueryFilters().AnyAsync(type => type.Id == w.Ship));
        Assert.Equal(0, await db.EntityTypeTombstones.CountAsync(tombstone => tombstone.EntityTypeId == w.Ship));
        var names = await db.EntityRevisions.Where(item => item.EntityId == w.Entry).Select(item => item.EntityTypeName).ToListAsync();
        Assert.Contains("Ship", names);
        Assert.DoesNotContain(names, name => name.StartsWith("deleted-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refused_mappings_leave_the_entry_in_the_trash_with_every_value()
    {
        var w = await LoreWorld("tombrefuse");
        var boat = await AddType(w, "Boat");
        var hull = await AddField(w, boat, new FieldDefinitionRequest("Hull", EntityFieldKind.ShortText, false, null, null, null));
        var rig = await AddField(w, boat, new FieldDefinitionRequest("Rig", EntityFieldKind.Select, false, null, null, ["Sloop"]));
        var flag = await AddField(w, boat, new FieldDefinitionRequest("Flag", EntityFieldKind.ShortText, true, null, null, null));
        var restore = $"{w.U}/trash/{w.Entry}/type-recovery/restore";

        var preview = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{w.Entry}/type-recovery?entityTypeId={boat}"))!;
        Assert.Equal([flag], preview.Target!.RequiredUnmapped);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Client.GetAsync($"{w.U}/trash/{w.Entry}/type-recovery?entityTypeId={w.ProjectType}")).StatusCode);

        await AssertCode(await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(w.Hull, hull)])),
            HttpStatusCode.Conflict, TrashTypeMapping.MappingIncompleteCode);
        await AssertCode(await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(w.Hull, rig), new(w.Rig, null)])),
            HttpStatusCode.BadRequest, TrashTypeMapping.FieldIncompatibleCode);
        await AssertCode(await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(w.Hull, hull), new(w.Rig, rig)])),
            HttpStatusCode.BadRequest, TrashTypeMapping.FieldIncompatibleCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(w.ProjectType, [new(w.Hull, null), new(w.Rig, null)]))).StatusCode);

        // The target's own required field is the update's to refuse, and that rolls the whole restore back.
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(w.Hull, hull), new(w.Rig, null)]))).StatusCode);
        Assert.True(await StillTrashedWithValuesAsync(w.Entry, 2));

        // Optional again, the same mapping restores; the value not kept stays readable in History.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            await db.EntityFieldDefinitions.Where(field => field.Id == flag).ExecuteUpdateAsync(set => set.SetProperty(field => field.IsRequired, false));
        }

        var done = await w.Client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(w.Hull, hull), new(w.Rig, null)]));
        done.EnsureSuccessStatusCode();
        Assert.Equal(["Rig"], (await done.Content.ReadFromJsonAsync<TrashRecoveryRestored>())!.DiscardedValues);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            var history = await db.EntityRevisions.Include(item => item.FieldValues).Where(item => item.EntityId == w.Entry && item.EntityTypeName == "Ship").SingleAsync();
            Assert.Contains(history.FieldValues, value => value.FieldName == "Rig");
        }
    }

    [Fact]
    public async Task A_link_the_target_field_s_limit_refuses_is_400_by_source_field_and_the_entry_stays()
    {
        var w = await LoreWorld("tomblink");
        var port = await AddType(w, "Port");
        var planet = await AddType(w, "Planet");
        var harbor = await PostId($"{w.U}/entities", new EntityRequest(port, "Harbor", null, CanonStatus.Draft, null, null, null), w.Client);
        var craft = await AddType(w, "Craft");
        var dock = await AddField(w, craft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: port));
        var skiff = await PostId($"{w.U}/entities", new EntityRequest(craft, "Skiff", null, CanonStatus.Draft, null, null,
            [new FieldValueInput(dock, null, null, null, null, null, harbor)]), w.Client);
        (await w.Client.DeleteAsync($"{w.U}/entities/{skiff}")).EnsureSuccessStatusCode();
        await TombstoneAsync(craft);
        var raft = await AddType(w, "Raft");
        var landing = await AddField(w, raft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: planet));

        var refused = await w.Client.PostAsJsonAsync($"{w.U}/trash/{skiff}/type-recovery/restore", new TrashRecoveryRestoreRequest(raft, [new(dock, landing)]));
        await AssertCode(refused, HttpStatusCode.BadRequest, TrashTypeMapping.FieldIncompatibleCode);
        Assert.True(await StillTrashedWithValuesAsync(skiff, 1));
    }

    [Fact]
    public async Task A_project_entry_recovers_into_its_own_project_s_types_only()
    {
        var w = await LoreWorld("tombproj");
        var unit = await PostId($"/api/projects/{w.Project}/entity-types", new ProjectEntityTypeRequest("Unit", null, null, null), w.Client);
        var entry = (await (await w.Client.PostAsJsonAsync($"/api/projects/{w.Project}/entities", new ProjectEntityRequest(unit, "Scout", null)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EntityDetail>())!.Id;
        (await w.Client.DeleteAsync($"/api/projects/{w.Project}/entities/{entry}")).EnsureSuccessStatusCode();
        await TombstoneAsync(unit);

        Assert.DoesNotContain(
            (await w.Client.GetFromJsonAsync<List<ProjectEntityTypeResponse>>($"/api/projects/{w.Project}/entity-types"))!, type => type.Id == unit);

        var preview = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{entry}/type-recovery"))!;
        Assert.Equal(w.Project, preview.Scope.ProjectId);
        Assert.Equal([w.ProjectType], preview.EligibleTypes.Select(type => type.Id));

        var restored = await w.Client.PostAsJsonAsync($"{w.U}/trash/{entry}/type-recovery/restore", new TrashRecoveryRestoreRequest(w.ProjectType, []));
        restored.EnsureSuccessStatusCode();
        Assert.Equal(w.ProjectType, (await restored.Content.ReadFromJsonAsync<TrashRecoveryRestored>())!.Entry.EntityTypeId);
    }

    [Fact]
    public async Task Erasing_the_last_trashed_entry_purges_the_tombstone()
    {
        var w = await LoreWorld("tomberase");

        (await w.Client.DeleteAsync($"{w.U}/trash/{w.Entry}")).EnsureSuccessStatusCode();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        Assert.False(await db.EntityTypes.IgnoreQueryFilters().AnyAsync(type => type.Id == w.Ship));
    }

    [Fact]
    public async Task A_backup_carries_the_tombstone_so_the_restored_entry_is_still_recoverable()
    {
        var w = await LoreWorld("tombbackup");
        var archive = await RawArchive(w.Client, Guid.Parse(w.U.Split('/')[^1]));

        var backup = RestoreTestClient.BackupOf(archive);
        Assert.Equal(62, backup.FormatVersion);
        Assert.Equal(("Ship", w.Ship), backup.Payload.EntityTypeTombstones!.Select(item => (item.OriginalName, item.EntityTypeId)).Single());

        var validated = await RestoreTestClient.Validated(w.Client, archive);
        var copy = $"/api/universes/{(await RestoreTestClient.Restored(w.Client, validated.Token, "Tombstone copy")).Id}";

        Assert.DoesNotContain((await w.Client.GetFromJsonAsync<List<EntityTypeResponse>>($"{copy}/entity-types"))!, type => type.Name.StartsWith("deleted-", StringComparison.Ordinal));
        var row = Assert.Single((await w.Client.GetFromJsonAsync<TrashPage>($"{copy}/trash"))!.Items);
        Assert.Equal((TrashRestoreBlock.TypeDeleted, "Ship"), (row.BlockedBy, row.EntityTypeName));
        var preview = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{copy}/trash/{row.Id}/type-recovery"))!;
        Assert.Equal(["Hull", "Rig"], preview.SourceFields.Select(field => field.Name));
    }

    private sealed record World(HttpClient Client, string U, Guid Ship, Guid Hull, Guid Rig, Guid Entry, Guid Project, Guid ProjectType);

    /// <summary>A lore type "Ship" with a text and a select field, one entry holding both, trashed and the type tombstoned.</summary>
    private async Task<World> LoreWorld(string tag)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, tag);
        var u = $"/api/universes/{universe.Id}";
        var w = new World(client, u, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty);
        var ship = await AddType(w, "Ship");
        var hull = await AddField(w, ship, new FieldDefinitionRequest("Hull", EntityFieldKind.ShortText, false, 0, null, null));
        var rigType = await client.PostAsJsonAsync($"{u}/entity-types/{ship}/fields", new FieldDefinitionRequest("Rig", EntityFieldKind.Select, false, 1, null, ["Brig", "Sloop"]));
        var rigField = (await rigType.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EntityTypeResponse>())!.Fields.Single(field => field.Name == "Rig");
        var entry = await PostId($"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null,
            [
                new FieldValueInput(hull, "Oak", null, null, null, null, null),
                new FieldValueInput(rigField.Id, null, null, null, null, [rigField.Options.Single(option => option.Value == "Brig").Id], null),
            ]), client);
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();
        await TombstoneAsync(ship);

        var project = await PostId("/api/projects", new ProjectRequest("Saga", ProjectKind.Game, ProjectLifecycle.Planning, null, null, universe.Id, null), client);
        var projectType = await PostId($"/api/projects/{project}/entity-types", new ProjectEntityTypeRequest("Crew", null, null, null), client);
        return w with { Ship = ship, Hull = hull, Rig = rigField.Id, Entry = entry, Project = project, ProjectType = projectType };
    }

    private static async Task<Guid> AddType(World w, string name) =>
        await PostId($"{w.U}/entity-types", new EntityTypeRequest(name, null, null, null, null), w.Client);

    private static async Task<Guid> AddField(World w, Guid type, FieldDefinitionRequest request) =>
        (await (await w.Client.PostAsJsonAsync($"{w.U}/entity-types/{type}/fields", request)).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<EntityTypeResponse>())!.Fields.Single(field => field.Name == request.Name).Id;

    private static async Task<Guid> PostId(string path, object body, HttpClient client)
    {
        var response = await client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>The tombstone the type delete writes from #639 on: the same shared core, called directly.</summary>
    private async Task TombstoneAsync(Guid typeId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        var type = await db.EntityTypes.IgnoreQueryFilters().SingleAsync(candidate => candidate.Id == typeId);
        await EntityTypeTombstones.TombstoneAsync(db, type, DateTime.UtcNow, CancellationToken.None);
        await db.SaveChangesAsync();
    }

    private async Task<bool> StillTrashedWithValuesAsync(Guid entryId, int values)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        return await db.Entities.IgnoreQueryFilters().AnyAsync(entity => entity.Id == entryId && entity.DeletedAt != null)
            && await db.EntityFieldValues.CountAsync(value => value.EntityId == entryId) == values;
    }

    private static async Task AssertCode(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}

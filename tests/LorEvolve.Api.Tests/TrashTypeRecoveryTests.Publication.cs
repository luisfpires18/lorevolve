using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Trash;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LorEvolve.Api.Tests;

/// <summary>A selected entry through a type recovery: the author chooses "keep selected" or "restore private" first.</summary>
public sealed partial class TrashTypeRecoveryTests
{
    [Fact]
    public async Task A_selected_entry_stays_selected_through_recovery_when_the_author_keeps_it()
    {
        var w = await LoreWorld("tombpubkeep");
        await SelectAsync(w.Entry);

        await RecoverAsync(w);

        Assert.Equal(ContentVisibility.Public, await VisibilityAsync(w.Entry));
    }

    [Fact]
    public async Task A_selected_entry_is_private_after_recovery_when_the_author_chose_restore_private()
    {
        var w = await LoreWorld("tombpubprivate");
        await SelectAsync(w.Entry);

        await RecoverAsync(w);
        // The client's "restore private" answer: the ordinary unpublish right after the recovery restore.
        (await w.Client.PostAsync($"{w.U}/entities/{w.Entry}/unpublish", null)).EnsureSuccessStatusCode();

        Assert.Equal(ContentVisibility.Private, await VisibilityAsync(w.Entry));
    }

    [Fact]
    public async Task An_editor_without_publish_rights_gets_a_private_entry_from_recovery()
    {
        var w = await CollaborationTestClient.NewSharedWorld(_factory, "tombpubeditor");
        var entry = await PlotTestClient.CreateEntity(w.Owner, w.U, "Selected wren");
        await SelectAsync(entry);
        (await w.Owner.DeleteAsync($"/api/universes/{w.U}/entities/{entry}")).EnsureSuccessStatusCode();
        Guid typeId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            typeId = await db.Entities.IgnoreQueryFilters().Where(candidate => candidate.Id == entry).Select(candidate => candidate.EntityTypeId).SingleAsync();
        }

        await TombstoneAsync(typeId);
        await RecoverAsync(w.Editor, $"/api/universes/{w.U}", entry);

        Assert.Equal(ContentVisibility.Private, await VisibilityAsync(entry));
    }

    private Task RecoverAsync(World w) => RecoverAsync(w.Client, w.U, w.Entry);

    private static async Task RecoverAsync(HttpClient client, string u, Guid entry)
    {
        var made = await client.PostAsJsonAsync($"{u}/trash/{entry}/type-recovery/type", new TrashRecoveryTypeRequest(null));
        var created = (await made.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<TrashRecoveryTypeCreated>())!;
        var target = (await client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{u}/trash/{entry}/type-recovery?entityTypeId={created.Id}"))!.Target!;
        (await client.PostAsJsonAsync($"{u}/trash/{entry}/type-recovery/restore", new TrashRecoveryRestoreRequest(created.Id, target.Suggested)))
            .EnsureSuccessStatusCode();
    }

    private async Task SelectAsync(Guid entryId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        var entity = await db.Entities.IgnoreQueryFilters().SingleAsync(candidate => candidate.Id == entryId);
        entity.Visibility = ContentVisibility.Public;
        await db.SaveChangesAsync();
    }

    private async Task<ContentVisibility> VisibilityAsync(Guid entryId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        return await db.Entities.IgnoreQueryFilters().Where(candidate => candidate.Id == entryId).Select(candidate => candidate.Visibility).SingleAsync();
    }
}

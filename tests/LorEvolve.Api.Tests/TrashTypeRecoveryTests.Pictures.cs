using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Trash;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>A picture whose inherited field was archived after the tombstone is mapped or knowingly dropped (#639).</summary>
public sealed partial class TrashTypeRecoveryTests
{
    [Fact]
    public async Task A_picture_in_an_inherited_field_archived_after_the_tombstone_needs_a_choice_before_it_goes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tombpic");
        var w = new World(client, $"/api/universes/{universe.Id}", Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty);
        var vessel = await AddType(w, "Vessel");
        var figure = await AddField(w, vessel, new FieldDefinitionRequest("Figure", EntityFieldKind.Image, false, 0, null, null));
        var ship = await PostId($"{w.U}/entity-types", new EntityTypeRequest("Ship", null, null, null, null, Parent: new EntityTypeParentChoice(vessel)), client);
        var raft = await PostId($"{w.U}/entity-types", new EntityTypeRequest("Raft", null, null, null, null, Parent: new EntityTypeParentChoice(vessel)), client);
        var boat = await AddType(w, "Boat");
        var entry = await PostId($"{w.U}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null, null), client);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            db.EntityFieldImages.Add(new EntityFieldImage
            {
                EntityId = entry,
                FieldDefinitionId = figure,
                AssetId = Guid.NewGuid(),
                OriginalKey = "originals/late.png",
                CropId = Guid.NewGuid(),
                CropKey = "crops/late.png",
                ContentType = "image/png",
                UploadedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        (await client.DeleteAsync($"{w.U}/entities/{entry}")).EnsureSuccessStatusCode();
        await TombstoneAsync(ship);
        (await client.PostAsync($"{w.U}/entity-types/{vessel}/fields/{figure}/archive", null)).EnsureSuccessStatusCode();

        // A sibling type still inherits the field, so the picture stays in place and needs no choice.
        var kept = (await client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{entry}/type-recovery?entityTypeId={raft}"))!;
        Assert.DoesNotContain(kept.SourceFields, field => field.Id == figure);

        // A type without it lists the picture, and a mapping that leaves it out is refused with the picture kept.
        var preview = (await client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{entry}/type-recovery?entityTypeId={boat}"))!;
        Assert.True(preview.SourceFields.Single(field => field.Id == figure).HasPicture);
        var restore = $"{w.U}/trash/{entry}/type-recovery/restore";
        await AssertCode(await client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [])),
            HttpStatusCode.Conflict, TrashTypeMapping.MappingIncompleteCode);
        Assert.True(await PictureAsync(entry));

        // Dropping it on purpose restores the entry and reports the picture as not kept.
        var done = await client.PostAsJsonAsync(restore, new TrashRecoveryRestoreRequest(boat, [new(figure, null)]));
        Assert.True(done.IsSuccessStatusCode, await done.Content.ReadAsStringAsync());
        Assert.Equal(["Figure"], (await done.Content.ReadFromJsonAsync<TrashRecoveryRestored>())!.DiscardedPictures);
        Assert.False(await PictureAsync(entry));
    }

    private async Task<bool> PictureAsync(Guid entryId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>().EntityFieldImages.AnyAsync(image => image.EntityId == entryId);
    }
}

using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Progression;
using LorEvolve.Api.Features.Trash;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>What a trashed entry holds that a recovery could not carry over keeps its type from being tombstoned (#610).</summary>
public sealed partial class TypeDeleteTrashTests
{
    [Fact]
    public async Task A_trashed_entry_holding_a_picture_in_an_archived_field_keeps_its_type_and_its_picture()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtpic");
        var u = $"/api/universes/{universe.Id}";
        var ship = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Ship", null, null, null, null));
        var figure = await AddField(client, u, ship, new FieldDefinitionRequest("Figure", EntityFieldKind.Image, false, 0, null, null));
        var entry = await PostId(client, $"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null, null));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            db.EntityFieldImages.Add(new EntityFieldImage
            {
                EntityId = entry,
                FieldDefinitionId = figure,
                AssetId = Guid.NewGuid(),
                OriginalKey = "originals/held.png",
                CropId = Guid.NewGuid(),
                CropKey = "crops/held.png",
                ContentType = "image/png",
                UploadedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        (await client.PostAsync($"{u}/entity-types/{ship}/fields/{figure}/archive", null)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();

        await AssertCode(await client.DeleteAsync($"{u}/entity-types/{ship}"), EntityTypeTombstones.TrashBlockedCode);
        await using var check = _factory.Services.CreateAsyncScope();
        Assert.True(await check.ServiceProvider.GetRequiredService<LorEvolveDbContext>().EntityFieldImages.AnyAsync(image => image.EntityId == entry));
    }

    [Fact]
    public async Task A_trashed_entry_holding_an_era_override_keeps_its_type()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "tdtera");
        var u = $"/api/universes/{universe.Id}";
        var ship = await PostId(client, $"{u}/entity-types", new EntityTypeRequest("Ship", null, null, null, null));
        var hull = await AddField(client, u, ship, new FieldDefinitionRequest("Hull", EntityFieldKind.ShortText, false, 0, null, null));
        var entry = await PostId(client, $"{u}/entities", new EntityRequest(ship, "Wren", null, CanonStatus.Draft, null, null, null));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            var era = new EntityEra { Id = Guid.NewGuid(), EntityId = entry, Name = "Early" };
            db.EntityEras.Add(era);
            db.EntityEraFieldValues.Add(new EntityEraFieldValue { Id = Guid.NewGuid(), EntityEraId = era.Id, FieldDefinitionId = hull, TextValue = "Pine" });
            await db.SaveChangesAsync();
        }

        (await client.DeleteAsync($"{u}/entities/{entry}")).EnsureSuccessStatusCode();

        await AssertCode(await client.DeleteAsync($"{u}/entity-types/{ship}"), EntityTypeTombstones.TrashBlockedCode);
    }
}

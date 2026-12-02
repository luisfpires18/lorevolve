using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Auth;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Trash;
using LorEvolve.Api.Features.Universes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LorEvolve.Api.Tests;

/// <summary>The starter types of <see cref="TypeManagementTests"/>: written once, at creation, and never by a read.</summary>
public sealed partial class TypeManagementTests
{
    // ---------- The starter types: written once, at creation, and never by a read ----------

    [Fact]
    public async Task A_new_universe_is_given_the_starter_types_when_it_is_created()
    {
        var (client, universe) = await SignedInWithUniverse("type-starters");

        // Written by the create itself, before anything has read the list.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            Assert.Equal(
                EntityTypeDefaults.Defaults.Select(each => each.Name).Order(),
                (await db.EntityTypes.Where(type => type.UniverseId == universe.Id).Select(type => type.Name).ToListAsync()).Order());
        }

        Assert.Equal(EntityTypeDefaults.Defaults.Count, (await Types(client, universe.Id)).Count);
    }

    [Fact]
    public async Task A_deleted_starter_type_is_not_put_back_by_reading_the_list()
    {
        var (client, universe) = await SignedInWithUniverse("type-delete-starter");
        var concept = await Type(client, universe.Id, "Concept");

        (await client.DeleteAsync($"/api/universes/{universe.Id}/entity-types/{concept.Id}")).EnsureSuccessStatusCode();

        for (var read = 0; read < 3; read++)
        {
            var types = await Types(client, universe.Id);
            Assert.DoesNotContain(types, type => type.Name == "Concept");
            Assert.Equal(EntityTypeDefaults.Defaults.Count - 1, types.Count);
        }
    }

    [Fact]
    public async Task A_universe_whose_author_deleted_every_type_stays_without_types()
    {
        var (client, universe) = await SignedInWithUniverse("type-delete-all");

        foreach (var type in await Types(client, universe.Id))
        {
            (await client.DeleteAsync($"/api/universes/{universe.Id}/entity-types/{type.Id}")).EnsureSuccessStatusCode();
        }

        // Read, and read again: a list is only read, and nothing comes back.
        Assert.Empty(await Types(client, universe.Id));
        Assert.Empty(await Types(client, universe.Id));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
        Assert.False(await db.EntityTypes.AnyAsync(type => type.UniverseId == universe.Id));
    }

    [Theory]
    [InlineData("Character", true)]
    [InlineData("Location", false)]
    public async Task Editing_a_name_and_icon_keeps_the_stored_family_tree_choice(string starter, bool eligible)
    {
        var (client, universe) = await SignedInWithUniverse($"type-family-{eligible}");
        var type = await Type(client, universe.Id, starter);
        Assert.Equal(eligible, type.FamilyTreeEligible);

        // As the Types screen's editor sends it, which shows no Family Tree choice: the stored value, sent back.
        (await client.PutAsJsonAsync(
            $"/api/universes/{universe.Id}/entity-types/{type.Id}",
            new EntityTypeRequest($"{starter} renamed", type.Description, "star", type.AccentColor, type.DisplayOrder, type.FamilyTreeEligible)))
            .EnsureSuccessStatusCode();
        Assert.Equal(eligible, (await Type(client, universe.Id, $"{starter} renamed")).FamilyTreeEligible);

        // And left out altogether, as any other caller may: kept as stored, never reset.
        (await client.PutAsJsonAsync(
            $"/api/universes/{universe.Id}/entity-types/{type.Id}",
            new EntityTypeRequest($"{starter} again", type.Description, "moon", type.AccentColor, type.DisplayOrder)))
            .EnsureSuccessStatusCode();
        var stored = await Type(client, universe.Id, $"{starter} again");
        Assert.Equal(eligible, stored.FamilyTreeEligible);
        Assert.Equal("moon", stored.Icon);
    }

    [Fact]
    public async Task Another_owner_cannot_rename_or_delete_a_type()
    {
        var (owner, universe) = await SignedInWithUniverse("type-owner");
        var location = await Type(owner, universe.Id, "Location");
        var intruder = await SignedInClient("user-type-intruder");

        var renamed = await intruder.PutAsJsonAsync(
            $"/api/universes/{universe.Id}/entity-types/{location.Id}",
            new EntityTypeRequest("Mine now", null, null, null, null));
        var deleted = await intruder.DeleteAsync($"/api/universes/{universe.Id}/entity-types/{location.Id}");

        Assert.Equal(HttpStatusCode.NotFound, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
        Assert.Equal("Location", (await Type(owner, universe.Id, "Location")).Name);
    }

    [Fact]
    public void The_backup_format_is_the_nested_types_version()
    {
        // A rename, an icon and the new icon keys are all values of columns a version 18 backup already carried; version 19
        // added only a type's parent (nested types, Product refinement 022). Later versions added a link field's target (20),
        // a moment's stories (21), a custom calendar (22) and type groups (23), which sit beside the types rather than in one.
        Assert.Equal(64, UniverseBackup.CurrentVersion);
    }
}

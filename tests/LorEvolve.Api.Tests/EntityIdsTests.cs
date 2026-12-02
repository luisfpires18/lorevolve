using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Selection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Select all across pages (LOREX-139): the ids endpoints name every row a list matches, under the filters the list
/// applies, and only the rows the caller may act on. Credentials are obviously synthetic.
/// </summary>
public sealed class EntityIdsTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task The_ids_match_the_list_under_every_filter_the_list_takes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "ids-parity");
        var u = universe.Id;
        var types = (await client.GetFromJsonAsync<List<EntityTypeResponse>>($"/api/universes/{u}/entity-types"))!;
        var character = types.First(type => type.Name == "Character").Id;
        var other = types.First(type => type.Id != character).Id;

        await Create(client, u, character, "Ember Vale", CanonStatus.Canon, ["Hero"]);
        await Create(client, u, character, "Ember Rook", CanonStatus.Idea, ["Hero"]);
        await Create(client, u, character, "Ash Wren", CanonStatus.Canon, []);
        await Create(client, u, other, "Ember Keep", CanonStatus.Canon, []);

        foreach (var query in new[] { "", "?search=Ember", $"?entityTypeId={character}", "?tag=hero", "?canonStatus=Canon", $"?entityTypeId={character}&search=Ember&canonStatus=Canon" })
        {
            var list = (await client.GetFromJsonAsync<EntityPage>($"/api/universes/{u}/entities{(query.Length == 0 ? "?" : query + "&")}pageSize=50"))!;
            var ids = (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids{query}"))!;

            Assert.Equal(list.TotalCount, ids.TotalCount);
            Assert.Equal(list.Items.Select(item => item.Id).Order(), ids.Items.Select(item => item.Id).Order());
        }

        var names = (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids?search=Ash"))!;
        Assert.Equal("Ash Wren", Assert.Single(names.Items).Name);
    }

    [Fact]
    public async Task A_trashed_entry_is_left_out_and_a_search_with_no_letter_names_nothing()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "ids-trashed");
        var u = universe.Id;
        var kept = await CreateEntity(client, u, "Kept");
        var gone = await CreateEntity(client, u, "Gone");
        (await client.DeleteAsync($"/api/universes/{u}/entities/{gone}")).EnsureSuccessStatusCode();

        var ids = (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids"))!;
        var nothing = (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids?search=%25"))!;

        Assert.Equal(kept, Assert.Single(ids.Items).Id);
        Assert.Equal(1, ids.TotalCount);
        Assert.Empty(nothing.Items);
    }

    [Fact]
    public async Task Another_owners_universe_is_not_found_and_a_field_filter_that_does_not_resolve_is_refused()
    {
        var (owner, universe) = await SignedInWithUniverse(_factory, "ids-owner");
        await CreateEntity(owner, universe.Id, "Private");
        var intruder = await SignedIn(_factory, "user-ids-intruder");

        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"/api/universes/{universe.Id}/entities/ids")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.GetAsync($"/api/universes/{universe.Id}/entities/ids?field={Guid.NewGuid()}:x")).StatusCode);
    }

    [Fact]
    public async Task Five_thousand_entries_come_back_whole_and_the_bulk_cap_of_one_hundred_still_holds()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "ids-large");
        var u = universe.Id;
        var seeded = Enumerable.Range(0, 5000).Select(_ => Guid.NewGuid()).ToList();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            var type = await db.EntityTypes.Where(row => row.UniverseId == u && row.Name == "Character").Select(row => row.Id).SingleAsync();
            var now = DateTime.UtcNow;
            db.Entities.AddRange(seeded.Select((id, index) => new LoreEntity
            {
                Id = id,
                UniverseId = u,
                EntityTypeId = type,
                Name = $"Entry {index:0000}",
                CanonStatus = CanonStatus.Idea,
                CreatedAt = now,
                UpdatedAt = now,
            }));
            await db.SaveChangesAsync();
        }

        var ids = (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids"))!;
        Assert.Equal(5000, ids.TotalCount);
        Assert.Equal(seeded.Order(), ids.Items.Select(item => item.Id).Order());

        var url = $"/api/universes/{u}/entities/bulk-trash";
        var batch = ids.Items.Take(100).Select(item => item.Id).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new BulkTrashRequest([.. ids.Items.Take(101).Select(item => item.Id)]))).StatusCode);

        // A stale id in a chunk refuses that chunk whole: nothing is written.
        var stale = await client.PostAsJsonAsync(url, new BulkTrashRequest([.. batch.Take(99), Guid.NewGuid()]));
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Equal(5000, (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids"))!.TotalCount);

        (await client.PostAsJsonAsync(url, new BulkTrashRequest(batch))).EnsureSuccessStatusCode();
        Assert.Equal(4900, (await client.GetFromJsonAsync<SelectionIds>($"/api/universes/{u}/entities/ids"))!.TotalCount);
    }

    private static async Task Create(HttpClient client, Guid universeId, Guid type, string name, CanonStatus canon, string[] tags) =>
        (await client.PostAsJsonAsync(
            $"/api/universes/{universeId}/entities",
            new EntityRequest(type, name, null, canon, null, tags, null))).EnsureSuccessStatusCode();
}

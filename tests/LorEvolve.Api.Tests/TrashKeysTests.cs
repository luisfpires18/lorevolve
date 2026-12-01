using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Selection;
using LorEvolve.Api.Features.Trash;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Select all in the Trash (LOREX-139): every row as kind, id and name, with no page. A row is its kind and its id, so two
/// kinds sharing an id are two rows, and a bulk delete of that pair erases each by its own kind.
/// </summary>
public sealed class TrashKeysTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Every_row_is_named_by_kind_and_id_and_matches_the_list()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "keys-all");
        var u = universe.Id;
        var entry = await CreateEntity(client, u, "Binned entry");
        var story = await CreateStory(client, u, "Binned story");
        await CreateEntity(client, u, "Stays live");
        (await client.DeleteAsync($"/api/universes/{u}/entities/{entry}")).EnsureSuccessStatusCode();
        (await client.DeleteAsync(Story(u, story))).EnsureSuccessStatusCode();

        var keys = (await client.GetFromJsonAsync<TrashKeysResponse>($"/api/universes/{u}/trash/keys"))!;
        var list = (await client.GetFromJsonAsync<TrashPage>($"/api/universes/{u}/trash?pageSize=50"))!;

        Assert.Equal(2, keys.TotalCount);
        Assert.Equal(
            list.Items.Select(item => (item.Kind, item.Id, item.Name)),
            keys.Items.Select(item => (item.Kind, item.Id, item.Name)));
        Assert.Contains(keys.Items, key => key is { Kind: TrashItemKind.Entry } && key.Id == entry && key.Name == "Binned entry");
        Assert.Contains(keys.Items, key => key is { Kind: TrashItemKind.Story } && key.Id == story);
    }

    [Fact]
    public async Task Two_kinds_sharing_an_id_are_two_rows_and_a_bulk_delete_erases_each_by_its_own_kind()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "keys-twin");
        var u = universe.Id;
        var entry = await CreateEntity(client, u, "Twin entry");
        var story = await CreateStory(client, u, "Twin story");
        (await client.DeleteAsync($"/api/universes/{u}/entities/{entry}")).EnsureSuccessStatusCode();
        (await client.DeleteAsync(Story(u, story))).EnsureSuccessStatusCode();

        // A story id is never an entry id in the wild; the key is kind plus id, so give the story the entry's id.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Stories SET Id = {entry} WHERE Id = {story}");
        }

        var keys = (await client.GetFromJsonAsync<TrashKeysResponse>($"/api/universes/{u}/trash/keys"))!;
        Assert.Equal(2, keys.TotalCount);
        Assert.All(keys.Items, key => Assert.Equal(entry, key.Id));
        Assert.Equal(
            [TrashItemKind.Entry, TrashItemKind.Story],
            keys.Items.Select(key => key.Kind).Order());

        var erased = await client.PostAsJsonAsync(
            $"/api/universes/{u}/trash/bulk-delete",
            new { items = keys.Items.Select(key => new { kind = (int)key.Kind, id = key.Id }).ToArray() });

        Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<TrashKeysResponse>($"/api/universes/{u}/trash/keys"))!.Items);
    }

    [Fact]
    public async Task Another_owner_is_not_found()
    {
        var (owner, universe) = await SignedInWithUniverse(_factory, "keys-owner");
        var intruder = await SignedIn(_factory, "user-keys-intruder");

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/universes/{universe.Id}/trash/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"/api/universes/{universe.Id}/trash/keys")).StatusCode);
    }
}

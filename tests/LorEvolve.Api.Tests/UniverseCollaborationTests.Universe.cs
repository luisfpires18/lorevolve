using System.Net;
using System.Net.Http.Json;
using System.Text;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Ideas;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Relationships;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Trash;
using LorEvolve.Api.Features.Universes;
using LorEvolve.Api.Features.WorldRules;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.ArticleTestClient;
using static LorEvolve.Api.Tests.CollaborationTestClient;
using static LorEvolve.Api.Tests.IdeaTestClient;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>The universe, its public face, its backups and the universe list in <see cref="UniverseCollaborationTests"/>.</summary>
public sealed partial class UniverseCollaborationTests
{
    // ---------- The universe and its public face stay the owner's ----------

    [Fact]
    public async Task Only_the_owner_renames_archives_or_deletes_the_universe()
    {
        var w = await NewSharedWorld(_factory, "comanage");
        var u = $"/api/universes/{w.U}";

        foreach (var who in new[] { w.Editor, w.Reviewer, w.Viewer })
        {
            await AssertDenied(await who.PutAsJsonAsync(u, new UpdateUniverseRequest("Taken over", null, null)), "rename");
            await AssertDenied(await who.PostAsync($"{u}/archive", null), "archive");
            await AssertDenied(await who.PostAsync($"{u}/unarchive", null), "unarchive");
            await AssertDenied(await who.DeleteAsync(u), "delete");
        }

        await Ok(w.Owner.PutAsJsonAsync(u, new UpdateUniverseRequest("Still mine", "Owner's words.", "#4f6bd6")));
        await Ok(w.Owner.PostAsync($"{u}/archive", null));

        // A collaborator follows the owner's archive: out of their default list, in it with archived ones.
        Assert.DoesNotContain((await UniverseList(w.Editor)).Items, item => item.Id == w.U);
        Assert.Contains((await UniverseList(w.Editor, "includeArchived=true")).Items, item => item.Id == w.U && item.IsArchived);
        await AssertDenied(await w.Editor.PostAsync($"{u}/unarchive", null), "unarchive archived");

        // Deleting it takes every membership with it.
        await Ok(w.Owner.DeleteAsync(u));
        await WithDb(_factory, async db => Assert.Equal(0, await db.UniverseMemberships.CountAsync(row => row.UniverseId == w.U)));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Editor.GetAsync(u)).StatusCode);
    }

    [Fact]
    public async Task Publication_is_the_owners_alone_and_public_reading_is_unchanged()
    {
        var (owner, _) = await PublishingTestClient.Account(_factory, "copub-owner");
        var (editor, editorId) = await PublishingTestClient.Account(_factory, "copub-editor");
        var (viewer, viewerId) = await PublishingTestClient.Account(_factory, "copub-viewer");
        var universe = await PublishingTestClient.Ready(owner, "Copub world");
        var u = universe.Id;
        await Join(_factory, u, editorId, UniverseRole.Editor);
        await Join(_factory, u, viewerId, UniverseRole.Viewer);
        var entry = await CreateEntity(owner, u, "Tidewarden");
        var story = await CreateStory(owner, u, "Tide book");
        var anonymous = PublishingTestClient.Anonymous(_factory);

        // The Editor edits the very entry they cannot publish.
        var entryType = (await owner.GetFromJsonAsync<EntityDetail>($"/api/universes/{u}/entities/{entry}"))!.EntityTypeId;
        await Ok(editor.PutVersionedAsync(
            $"/api/universes/{u}/entities/{entry}",
            new EntityRequest(entryType, "Tidewarden", "Edited by the editor.", CanonStatus.Canon, null, null, null)));

        foreach (var who in new[] { editor, viewer })
        {
            await AssertDenied(await PublishingTestClient.Publish(who, u), "publish");
            await AssertDenied(await PublishingTestClient.SaveDetails(who, u, "Rewritten", UniverseCategory.Books), "details");
            await AssertDenied(await who.PostAsync($"/api/universes/{u}/entities/{entry}/publish", null), "publish entry");
            await AssertDenied(await who.PostAsync($"/api/universes/{u}/stories/{story}/publish", null), "publish story");
            await AssertDenied(await PublishingTestClient.UploadArtwork(who, u, PublishingTestClient.Png(1600, 1000)), "artwork");
            await AssertDenied(await who.DeleteAsync($"/api/universes/{u}/artwork"), "remove artwork");
        }

        var published = await PublishingTestClient.Published(owner, u);
        await Ok(owner.PostAsync($"/api/universes/{u}/entities/{entry}/publish", null));
        var slug = published.PublicSlug!;
        Assert.NotNull(await PublishingTestClient.PublicBySlug(anonymous, slug));

        // Members cannot take it back down, and the public page never names them.
        foreach (var who in new[] { editor, viewer })
        {
            await AssertDenied(await PublishingTestClient.Unpublish(who, u), "unpublish");
            await AssertDenied(await who.PostAsync($"/api/universes/{u}/entities/{entry}/unpublish", null), "unpublish entry");
        }

        var page = await anonymous.GetStringAsync($"{PublishingTestClient.PublicRoute}/{slug}");
        var lore = await anonymous.GetStringAsync($"{PublishingTestClient.PublicRoute}/{slug}/lore");
        Assert.Contains("Tidewarden", lore, StringComparison.Ordinal);
        foreach (var text in new[] { page, lore })
        {
            Assert.DoesNotContain("copub-editor", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(editorId, text, StringComparison.Ordinal);
            Assert.DoesNotContain("accessRole", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------- Backups ----------

    [Fact]
    public async Task Only_the_owner_exports_and_the_backup_carries_no_membership()
    {
        var w = await NewSharedWorld(_factory, "cobackup");

        foreach (var who in new[] { w.Editor, w.Reviewer, w.Viewer })
        {
            await AssertDenied(await who.GetAsync($"/api/universes/{w.U}/export"), "export");
        }

        await AssertHidden(await w.Outsider.GetAsync($"/api/universes/{w.U}/export"), "outsider export");

        var archive = await RawArchive(w.Owner, w.U);
        var document = DocumentText(archive);
        Assert.Equal(65, UniverseBackup.CurrentVersion);
        Assert.Equal(LorEvolve.Api.Features.Export.UniverseBackup.CurrentVersion, (await Backup(w.Owner, w.U)).FormatVersion);
        foreach (var id in new[] { w.OwnerId, w.EditorId, w.ReviewerId, w.ViewerId })
        {
            Assert.DoesNotContain(id, document, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var word in new[] { "membership", "member", "collaborator", "accessRole", "cobackup-editor", "cobackup-reviewer", "cobackup-viewer" })
        {
            Assert.DoesNotContain(word, document, StringComparison.OrdinalIgnoreCase);
        }

        // Restored by its owner, and by an Editor holding a copy: each gets a universe of their own and nobody else's.
        var mine = await RestoreTestClient.RestoreArchive(w.Owner, archive, "Cobackup restored");
        var theirs = await RestoreTestClient.RestoreArchive(w.Editor, archive, "Cobackup editor copy");
        Assert.Equal(UniverseRole.Owner, mine.AccessRole);
        Assert.Equal(UniverseRole.Owner, theirs.AccessRole);

        await WithDb(_factory, async db =>
        {
            Assert.Equal(w.OwnerId, await db.Universes.Where(row => row.Id == mine.Id).Select(row => row.OwnerId).SingleAsync());
            Assert.Equal(w.EditorId, await db.Universes.Where(row => row.Id == theirs.Id).Select(row => row.OwnerId).SingleAsync());
            Assert.Equal(0, await db.UniverseMemberships.CountAsync(row => row.UniverseId == mine.Id || row.UniverseId == theirs.Id));
            Assert.Equal(3, await db.UniverseMemberships.CountAsync(row => row.UniverseId == w.U));
        });

        foreach (var who in new[] { w.Reviewer, w.Viewer, w.Outsider })
        {
            await AssertHidden(await who.GetAsync($"/api/universes/{mine.Id}"), "restored for owner");
            await AssertHidden(await who.GetAsync($"/api/universes/{theirs.Id}"), "restored for editor");
        }

        await AssertHidden(await w.Editor.GetAsync($"/api/universes/{mine.Id}"), "editor on owner's restore");
        await AssertHidden(await w.Owner.GetAsync($"/api/universes/{theirs.Id}"), "owner on editor's restore");
    }

    // ---------- The universe list ----------

    [Fact]
    public async Task The_list_holds_owned_and_shared_universes_with_the_callers_role_and_nothing_else()
    {
        var w = await NewSharedWorld(_factory, "colist");
        var editorsOwn = await CreateUniverse(w.Editor, "Colist editor's own");
        var stranger = await CreateUniverse(w.Outsider, "Colist stranger");

        // A malformed row naming the owner as a member: still listed once, still the owner's.
        await Join(_factory, w.U, w.OwnerId, UniverseRole.Viewer);

        var expected = new Dictionary<Who, UniverseRole>
        {
            [Who.Owner] = UniverseRole.Owner,
            [Who.Editor] = UniverseRole.Editor,
            [Who.Reviewer] = UniverseRole.Reviewer,
            [Who.Viewer] = UniverseRole.Viewer,
        };

        foreach (var (who, role) in expected)
        {
            var page = await UniverseList(w.Client(who));
            Assert.Equal(role, Assert.Single(page.Items, item => item.Id == w.U).AccessRole);
            Assert.DoesNotContain(page.Items, item => item.Id == stranger.Id);
            Assert.Equal(page.Items.Count, page.TotalCount);

            var detail = (await w.Client(who).GetFromJsonAsync<UniverseDetail>($"/api/universes/{w.U}"))!;
            Assert.Equal(role, detail.AccessRole);
        }

        Assert.DoesNotContain((await UniverseList(w.Outsider)).Items, item => item.Id == w.U);

        // The Editor's page: their own and the shared one, counted and searched together, paged without repeats.
        var editors = await UniverseList(w.Editor);
        Assert.Equal(2, editors.TotalCount);
        Assert.Equal(UniverseRole.Owner, Assert.Single(editors.Items, item => item.Id == editorsOwn.Id).AccessRole);
        Assert.Equal(w.U, Assert.Single((await UniverseList(w.Editor, "search=Shared")).Items).Id);
        var first = await UniverseList(w.Editor, "pageSize=1&page=1");
        var second = await UniverseList(w.Editor, "pageSize=1&page=2");
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.NotEqual(Assert.Single(first.Items).Id, Assert.Single(second.Items).Id);

        // A list row says nothing about anyone else.
        var raw = await w.Editor.GetStringAsync("/api/universes");
        foreach (var other in new[] { w.OwnerId, w.ReviewerId, w.ViewerId, "colist-owner", "colist-viewer" })
        {
            Assert.DoesNotContain(other, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_list_and_a_routed_check_are_fixed_query_counts()
    {
        var (client, userId) = await PublishingTestClient.Account(_factory, "coqueries");
        var owners = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var (other, _) = await PublishingTestClient.Account(_factory, $"coqueries-{index}");
            var shared = await CreateUniverse(other, $"Coqueries shared {index}");
            await Join(_factory, shared.Id, userId, UniverseRole.Viewer);
            owners.Add(shared.Id);
        }

        var own = await CreateUniverse(client, "Coqueries own");

        // The list: one count and one page, however many universes are shared - no lookup per row.
        UniversePage page;
        using (var counter = new CommandCounter([userId]))
        {
            page = await UniverseList(client);
            Assert.Equal(2, counter.Count);
        }

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(UniverseRole.Viewer, page.Items.Single(item => item.Id == owners[0]).AccessRole);

        // A routed read: the access check is one query, on top of the read itself.
        var (readQueries, _) = await CommandCounter.CountAsync([owners[0]], () => client.GetStringAsync($"/api/universes/{owners[0]}"));
        Assert.Equal(2, readQueries);
    }
}

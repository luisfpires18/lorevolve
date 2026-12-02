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

/// <summary>
/// What each collaborator may actually do (ADR 0041), as whole flows rather than single refusals - those are
/// <see cref="UniverseAccessMatrixTests"/>. An Editor writes every family of content, manages types, trashes and
/// restores, and uses history; the Trash's erase, the universe itself, publication and backups stay the owner's. A
/// Reviewer and a Viewer read. Nobody's ideas cross over, and a membership never leaves the database in a backup.
/// </summary>
public sealed partial class UniverseCollaborationTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    // ---------- The capability matrix itself ----------

    [Theory]
    [InlineData(UniverseRole.Owner, "Read EditContent ManageTrash ManageHistory PermanentlyDelete ManageUniverse Publish Backup ManageCollaborators Comment ResolveComments SuggestChanges ResolveSuggestedChanges PrivateNotes")]
    [InlineData(UniverseRole.Editor, "Read EditContent ManageTrash ManageHistory Comment ResolveComments SuggestChanges ResolveSuggestedChanges")]
    [InlineData(UniverseRole.Reviewer, "Read Comment SuggestChanges")]
    [InlineData(UniverseRole.Viewer, "Read")]
    public void Each_role_carries_exactly_its_capabilities(UniverseRole role, string expected)
    {
        var granted = Enum.GetValues<UniverseCapability>().Where(capability => UniverseAccess.Allows(role, capability));
        Assert.Equal(expected, string.Join(' ', granted));
    }

    [Fact]
    public void A_role_the_matrix_does_not_know_carries_nothing() =>
        Assert.DoesNotContain(Enum.GetValues<UniverseCapability>(), capability => UniverseAccess.Allows((UniverseRole)99, capability));

    // ---------- An Editor edits ----------

    [Fact]
    public async Task An_editor_creates_and_edits_every_family_of_content()
    {
        var w = await NewSharedWorld(_factory, "coedit");
        var c = w.Editor;
        var u = $"/api/universes/{w.U}";

        // Lore, its taxonomy and its media.
        var created = await PostJson<EntityDetail>(c, $"{u}/entities", new EntityRequest(w.CharacterType, "Editor's heir", null, CanonStatus.Draft, null, null, null));
        await Ok(c.PutVersionedAsync($"{u}/entities/{created.Id}", new EntityRequest(w.CharacterType, "Editor's heir", "Now canon.", CanonStatus.Canon, null, null, null)));
        await Ok(c.PostAsJsonAsync($"{u}/entities/bulk", new BulkEntityRequest([new BulkEntityRow(w.CharacterType, "Bulk heir", CanonStatus.Canon)])));
        await WriteArticle(c, w.U, created.Id, Doc("Written by an editor."));
        await UploadImage(c, w.U, created.Id);

        var type = await PostJson<EntityTypeResponse>(c, $"{u}/entity-types", new EntityTypeRequest("Relic", null, null, null, null));
        await Ok(c.PutAsJsonAsync($"{u}/entity-types/{type.Id}", new EntityTypeRequest("Relics", null, null, null, null)));
        await Ok(c.PostAsJsonAsync($"{u}/entity-types/{type.Id}/reorder", new EntityTypeReorderRequest(0, null)));
        await Ok(c.PutAsJsonAsync($"{u}/entity-types/{type.Id}", new EntityTypeRequest("Relics", null, null, null, null, Parent: new EntityTypeParentChoice(w.CharacterType))));
        await Ok(c.PutAsJsonAsync($"{u}/entity-types/{type.Id}", new EntityTypeRequest("Relics", null, null, null, null, Parent: new EntityTypeParentChoice(null))));
        var withField = await PostJson<EntityTypeResponse>(c, $"{u}/entity-types/{type.Id}/fields", new FieldDefinitionRequest("Forged by", EntityFieldKind.ShortText, false, null, null, null));
        await Ok(c.DeleteAsync($"{u}/entity-types/{type.Id}/fields/{withField.Fields.Single().Id}"));
        await Ok(c.DeleteAsync($"{u}/entity-types/{type.Id}"));

        // Relationships, timeline, chronology, rules, terms, Canon.
        var kind = await PostJson<RelationshipTypeResponse>(c, $"{u}/relationship-types", new RelationshipTypeRequest("Rival of", null, true, null, null));
        var link = await PostJson<RelationshipDetail>(c, $"{u}/relationships", new RelationshipRequest(kind.Id, created.Id, w.Entry, CanonStatus.Canon, null, null, null));
        await Ok(c.PutAsJsonAsync($"{u}/relationships/{link.Id}", new RelationshipRequest(kind.Id, created.Id, w.Entry, CanonStatus.Canon, null, null, "Bitter.")));
        await Ok(c.DeleteAsync($"{u}/relationships/{link.Id}"));
        var moment = await RuleValidationTestClient.CreateMoment(c, w.U, RuleValidationTestClient.Moment("The editor's flood", null));
        await RuleValidationTestClient.UpdateMoment(c, w.U, moment.Id, RuleValidationTestClient.Moment("The editor's great flood", null));
        await Ok(c.PutAsJsonAsync($"{u}/chronology", new LorEvolve.Api.Features.Chronology.ChronologyRequest([])));
        var rule = await WorldRuleTestClient.CreateRule(c, w.U, "Salt binds");
        await WorldRuleTestClient.SaveRule(c, w.U, rule, description: "Edited by an editor.");
        var term = await RuleValidationTestClient.EventKind(c, w.U, "Abdication");
        await Ok(RuleValidationTestClient.RenameTerm(c, w.U, term.Id, "Crowning"));
        await RuleValidationTestClient.Evaluate(c, w.U);

        // Stories, arcs, chapters, scenes, beats, manuscripts.
        var story = await CreateStory(c, w.U, "The editor's book");
        await PutJson<StoryDetail>(c, Story(w.U, story), new StoryRequest("The editor's book", "A premise.", StoryStatus.Drafting));
        var chapter = await CreateChapter(c, w.U, story, "One");
        var scene = await CreateScene(c, w.U, story, "Opening", chapter);
        await Ok(c.PutAsJsonAsync($"{Story(w.U, story)}/scenes/{scene}/position", new ScenePositionRequest(null, 0)));
        await ManuscriptTestClient.WriteManuscript(c, w.U, story, scene, "Prose by an editor.");
        var arc = await CreateArc(c, w.U, story, "Rise");
        await MoveChapterToArc(c, w.U, story, chapter, arc.Id);
        await SetBeats(c, w.U, story, scene, "First steps");

        // The owner sees every word of it.
        Assert.Equal("Now canon.", (await w.Owner.GetFromJsonAsync<EntityDetail>($"{u}/entities/{created.Id}"))!.Summary);
        Assert.Equal("Prose by an editor.", (await ManuscriptTestClient.ReadManuscript(w.Owner, w.U, story, scene)).Content);
        var read = await ReadStory(w.Owner, w.U, story);
        Assert.Equal(arc.Id, Assert.Single(read.Chapters).PlotArcId);
        Assert.Equal("First steps", Assert.Single(read.Scenes.Single(candidate => candidate.Id == scene).Beats!).Title);
    }

    [Fact]
    public async Task An_editor_reads_and_restores_history()
    {
        var w = await NewSharedWorld(_factory, "cohistory");
        var e = $"/api/universes/{w.U}/entities/{w.Entry}";

        Assert.NotEmpty((await w.Editor.GetFromJsonAsync<List<EntityRevisionSummary>>($"{e}/revisions"))!);
        await Ok(VersionTestClient.RestoreEntryVersion(w.Editor, e, w.EntryRevision));

        var article = await ReadArticle(w.Editor, w.U, w.Entry);
        await Ok(RestoreArticle(w.Editor, w.U, w.Entry, w.ArticleRevision, article.Version));

        var scene = ManuscriptTestClient.Manuscript(w.U, w.Story, w.Scene);
        var manuscript = await ManuscriptTestClient.ReadManuscript(w.Editor, w.U, w.Story, w.Scene);
        await Ok(w.Editor.PostAsJsonAsync($"{scene}/revisions/{w.ManuscriptRevision}/restore", new SceneManuscriptRestoreRequest(manuscript.Version)));
        Assert.Equal("She walked.", (await ManuscriptTestClient.ReadManuscript(w.Owner, w.U, w.Story, w.Scene)).Content);
    }

    // ---------- The Trash: Editors trash and restore, only the owner erases ----------

    [Fact]
    public async Task An_editor_trashes_lists_and_restores_but_the_trash_stays_the_owners_to_erase()
    {
        var w = await NewSharedWorld(_factory, "cotrash");
        var u = $"/api/universes/{w.U}";

        // Trash: one by one and in bulk.
        var bulkA = await CreateEntity(w.Owner, w.U, "Bulk A");
        var bulkB = await CreateEntity(w.Owner, w.U, "Bulk B");
        await Ok(w.Editor.DeleteAsync($"{u}/entities/{w.Other}"));
        await Ok(w.Editor.PostAsJsonAsync($"{u}/entities/bulk-trash", new BulkTrashRequest([bulkA, bulkB])));
        await Ok(w.Editor.DeleteAsync(Arc(w.U, w.Story, w.Arc)));
        await Ok(w.Editor.DeleteAsync($"{Story(w.U, w.Story)}/scenes/{w.Scene}"));
        await Ok(w.Editor.DeleteAsync($"{Story(w.U, w.Story)}/chapters/{w.Chapter}"));
        await Ok(w.Editor.DeleteAsync(WorldRuleTestClient.Rule(w.U, w.Rule)));
        await Ok(w.Editor.DeleteAsync(Story(w.U, w.Story)));

        var listed = (await w.Editor.GetFromJsonAsync<TrashPage>($"{u}/trash?pageSize=50"))!;
        Assert.Contains(listed.Items, item => item.Id == w.Other);
        Assert.Contains(listed.Items, item => item.Id == w.Story);

        // Restore: every kind, from the owner's own trashing too.
        var t = $"{u}/trash";
        await Ok(w.Editor.PostAsync($"{t}/{w.Other}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/{w.Trash.Entry}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/stories/{w.Trash.Story}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/chapters/{w.Trash.Chapter}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/scenes/{w.Trash.Scene}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/plot-arcs/{w.Trash.Arc}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/world-rules/{w.Trash.Rule}/restore", null));
        await Ok(w.Editor.PostAsync($"{t}/stories/{w.Story}/restore", null));

        // Reviewers and Viewers neither see nor touch it.
        foreach (var reader in new[] { w.Reviewer, w.Viewer })
        {
            await AssertDenied(await reader.GetAsync($"{u}/trash"), "trash list");
            await AssertDenied(await reader.PostAsync($"{t}/{bulkA}/restore", null), "restore");
            await AssertDenied(await reader.DeleteAsync($"{u}/entities/{w.Entry}"), "trash entry");
            await AssertDenied(await reader.PostAsJsonAsync($"{u}/entities/bulk-trash", new BulkTrashRequest([w.Entry])), "bulk trash");
        }

        Assert.True(await LiveEntry(w.Entry));
        Assert.False(await LiveEntry(bulkA));
    }

    [Fact]
    public async Task No_editor_erases_anything_from_the_trash_and_the_owner_still_can()
    {
        var w = await NewSharedWorld(_factory, "coerase");
        var t = $"/api/universes/{w.U}/trash";

        // Things the Editor trashed themselves are no exception.
        var own = await CreateEntity(w.Editor, w.U, "Editor's own");
        await Ok(w.Editor.DeleteAsync($"/api/universes/{w.U}/entities/{own}"));

        var routes = new[]
        {
            $"{t}/{w.Trash.Entry}",
            $"{t}/{own}",
            $"{t}/stories/{w.Trash.Story}",
            $"{t}/chapters/{w.Trash.Chapter}",
            $"{t}/scenes/{w.Trash.Scene}",
            $"{t}/plot-arcs/{w.Trash.Arc}",
            $"{t}/world-rules/{w.Trash.Rule}",
            $"{t}/relationships/{w.Trash.Relationship}",
            $"{t}/timeline/{w.Trash.Moment}",
        };

        var mixed = new BulkTrashDeleteRequest(
        [
            new TrashSelection(TrashItemKind.Entry, w.Trash.Entry),
            new TrashSelection(TrashItemKind.Entry, own),
            new TrashSelection(TrashItemKind.Story, w.Trash.Story),
            new TrashSelection(TrashItemKind.Chapter, w.Trash.Chapter),
            new TrashSelection(TrashItemKind.Scene, w.Trash.Scene),
            new TrashSelection(TrashItemKind.PlotArc, w.Trash.Arc),
            new TrashSelection(TrashItemKind.WorldRule, w.Trash.Rule),
            new TrashSelection(TrashItemKind.Relationship, w.Trash.Relationship),
            new TrashSelection(TrashItemKind.TimelineEvent, w.Trash.Moment),
        ]);

        foreach (var who in new[] { w.Editor, w.Reviewer, w.Viewer })
        {
            foreach (var route in routes)
            {
                await AssertDenied(await who.DeleteAsync(route), route);
            }

            await AssertDenied(await who.PostAsJsonAsync($"{t}/bulk-delete", mixed), "bulk erase");
        }

        Assert.Equal(9, (await w.Owner.GetFromJsonAsync<TrashPage>($"{t}?pageSize=50"))!.TotalCount);

        // The owner erases one alone and the rest in one mixed bulk.
        await Ok(w.Owner.DeleteAsync(routes[0]));
        var erased = await w.Owner.PostAsJsonAsync($"{t}/bulk-delete", new BulkTrashDeleteRequest([.. mixed.Items!.Skip(1)]));
        await Ok(Task.FromResult(erased));
        Assert.Equal(0, (await w.Owner.GetFromJsonAsync<TrashPage>(t))!.TotalCount);
    }

    // ---------- Ideas stay the account's ----------

    [Fact]
    public async Task Sharing_a_universe_never_shares_an_idea()
    {
        var w = await NewSharedWorld(_factory, "coideas");
        var ownersIdea = await CreateIdea(w.Owner, "Ember secret", "The heir is alive.", w.U, [Ref(IdeaReferenceKind.Entity, w.Entry)]);
        var editorsIdea = await CreateIdea(w.Editor, "Editor's private hunch", "Nobody else reads this.", (await CreateUniverse(w.Editor, "Colist editor's hunch world")).Id);

        Assert.DoesNotContain(await ListedTitles(w.Editor), title => title == "Ember secret");
        Assert.DoesNotContain(await ListedTitles(w.Owner), title => title == "Editor's private hunch");
        Assert.Equal(HttpStatusCode.NotFound, (await w.Editor.GetAsync(Idea(ownersIdea.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync(Idea(editorsIdea.Id))).StatusCode);

        // Universe search reads the caller's own ideas only.
        var ownerSearch = await w.Owner.GetStringAsync($"/api/universes/{w.U}/search?q=Ember");
        var editorSearch = await w.Editor.GetStringAsync($"/api/universes/{w.U}/search?q=Ember");
        Assert.Contains("Ember secret", ownerSearch, StringComparison.Ordinal);
        Assert.DoesNotContain("Ember secret", editorSearch, StringComparison.Ordinal);
        Assert.Contains("Ember Vale", editorSearch, StringComparison.Ordinal);

        // An idea still points only into its author's own universes (unchanged, ADR 0041 follow-up).
        var assigned = await w.Editor.PostAsJsonAsync(Ideas, new IdeaRequest("Into the shared world", null, w.U, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, assigned.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Editor.GetAsync($"{Ideas}/reference-targets?universeId={w.U}&kind=0")).StatusCode);

        // And the owner's backup, which carries the owner's ideas, is not the Editor's to take.
        await AssertDenied(await w.Editor.GetAsync($"/api/universes/{w.U}/export"), "export");
    }

    // ---------- Helpers ----------

    private static async Task<UniversePage> UniverseList(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<UniversePage>($"/api/universes?{query}"))!;

    private async Task<bool> LiveEntry(Guid id)
    {
        var live = false;
        await WithDb(_factory, async db => live = await db.Entities.AnyAsync(row => row.Id == id && row.DeletedAt == null));
        return live;
    }
}

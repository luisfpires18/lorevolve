using LorEvolve.Api.Features.ComicCollections;
using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.CinemaSagas;
using LorEvolve.Api.Features.Comments;
using LorEvolve.Api.Features.Knowledge;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Maps;
using LorEvolve.Api.Features.Progression;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Relationships;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Systems;
using LorEvolve.Api.Features.Trash;
using LorEvolve.Api.Features.Universes;
using LorEvolve.Api.Features.WorldRules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LorEvolve.Api.Tests.CollaborationTestClient;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Every private route under a universe, asked by every role (ADR 0041). The catalog below is written out by hand from
/// the permission matrix - not derived from <see cref="UniverseAccess.Allows"/> - so the code is held to the decision,
/// not to itself. A route added under a universe and left out of here is a gap: <see cref="Every_universe_route_is_in_the_catalog"/>
/// fails until it is classified.
///
/// Refusals change nothing, so one universe serves every refusal; what members may do runs in
/// <see cref="UniverseCollaborationTests"/>.
/// </summary>
public sealed partial class UniverseAccessMatrixTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    /// <summary>Who may use a route.</summary>
    private enum May
    {
        /// <summary>Every member: owner, Editor, Reviewer, Viewer.</summary>
        Read,

        /// <summary>The owner, Editors and Reviewers: review comments (043) and suggested changes (045).</summary>
        Comment,

        /// <summary>The owner and Editors.</summary>
        Edit,

        /// <summary>The owner alone.</summary>
        Own,
    }

    private sealed record Call(string Name, HttpMethod Method, string Path, May May, Func<HttpContent?>? Body = null)
    {
        public HttpRequestMessage Request(string path) => new(Method, path) { Content = Body?.Invoke() };
    }

    private static Func<HttpContent?> Json(object body) => () => JsonContent.Create(body);

    private static readonly HttpMethod Get = HttpMethod.Get;
    private static readonly HttpMethod Post = HttpMethod.Post;
    private static readonly HttpMethod Put = HttpMethod.Put;
    private static readonly HttpMethod Delete = HttpMethod.Delete;

    /// <summary>Every route that names a universe, with a body that would be accepted. Ids the gate never reaches are random.</summary>
    private static List<Call> Catalog(SharedWorld w)
    {
        var u = $"/api/universes/{w.U}";
        var e = $"{u}/entities/{w.Entry}";
        var s = $"{u}/stories/{w.Story}";
        var scene = $"{s}/scenes/{w.Scene}";
        var t = $"{u}/trash";
        var any = Guid.NewGuid();
        var entry = new EntityRequest(w.CharacterType, "Ember Vale", "Edited.", CanonStatus.Canon, null, null, null);

        return
        [
            // ---------- The universe itself ----------
            new("universe", Get, u, May.Read),
            new("rename universe", Put, u, May.Own, Json(new UpdateUniverseRequest("Renamed", "Changed", "#112233"))),
            new("archive universe", Post, $"{u}/archive", May.Own),
            new("unarchive universe", Post, $"{u}/unarchive", May.Own),
            new("delete universe", Delete, u, May.Own),

            // ---------- Lore ----------
            new("entries", Get, $"{u}/entities", May.Read),
            new("entry", Get, e, May.Read),
            new("tags", Get, $"{u}/tags", May.Read),
            new("create entry", Post, $"{u}/entities", May.Edit, Json(entry with { Name = "New one" })),
            new("bulk create", Post, $"{u}/entities/bulk", May.Edit, Json(new BulkEntityRequest([new BulkEntityRow(w.CharacterType, "Bulk one", CanonStatus.Canon)]))),
            new("edit entry", Put, e, May.Edit, Json(entry)),
            new("trash entry", Delete, $"{u}/entities/{w.Other}", May.Edit),
            new("bulk trash", Post, $"{u}/entities/bulk-trash", May.Edit, Json(new BulkTrashRequest([w.Other]))),

            new("types", Get, $"{u}/entity-types", May.Read),
            new("create type", Post, $"{u}/entity-types", May.Edit, Json(new EntityTypeRequest("Relic", null, null, null, null))),
            new("edit type", Put, $"{u}/entity-types/{w.CharacterType}", May.Edit, Json(new EntityTypeRequest("Person", null, null, null, null))),
            new("delete type", Delete, $"{u}/entity-types/{any}", May.Edit),
            new("move type", Post, $"{u}/entity-types/{w.CharacterType}/move", May.Edit, Json(new EntityTypeMoveRequest("down"))),
            new("reorder type", Post, $"{u}/entity-types/{w.CharacterType}/reorder", May.Edit, Json(new EntityTypeReorderRequest(0, null))),
            new("add field", Post, $"{u}/entity-types/{w.CharacterType}/fields", May.Edit, Json(new FieldDefinitionRequest("Motto", EntityFieldKind.ShortText, false, null, null, null))),
            new("edit field", Put, $"{u}/entity-types/{w.CharacterType}/fields/{any}", May.Edit, Json(new FieldDefinitionRequest("Motto", EntityFieldKind.ShortText, false, null, null, null))),
            new("delete field", Delete, $"{u}/entity-types/{w.CharacterType}/fields/{any}", May.Edit),
            new("archive field", Post, $"{u}/entity-types/{w.CharacterType}/fields/{any}/archive", May.Edit),
            new("restore field", Post, $"{u}/entity-types/{w.CharacterType}/fields/{any}/restore", May.Edit, Json(new FieldRestoreRequest())),
            new("save field layout", Put, $"{u}/entity-types/{w.CharacterType}/field-layout", May.Edit, Json(new FieldLayoutRequest([], 1))),
            new("type groups", Get, $"{u}/entity-type-groups", May.Read),
            new("create type group", Post, $"{u}/entity-type-groups", May.Edit, Json(new EntityTypeGroupCreateRequest("Matrix group"))),
            new("order type groups", Put, $"{u}/entity-type-groups/order", May.Edit, Json(new EntityTypeGroupOrderRequest([]))),
            new("rename type group", Put, $"{u}/entity-type-groups/{any}", May.Edit, Json(new EntityTypeGroupRenameRequest("Renamed group"))),
            new("delete type group", Delete, $"{u}/entity-type-groups/{any}", May.Edit),
            new("type group family tree", Put, $"{u}/entity-type-groups/{any}/family-tree", May.Edit, Json(new EntityTypeGroupFamilyTreeRequest(true))),

            new("type templates", Get, $"{u}/type-templates", May.Read),
            new("type template", Get, $"{u}/type-templates/{any}", May.Read),
            new("create type template", Post, $"{u}/type-templates", May.Edit, Json(new ProjectEntityTypeRequest("Matrix template", null, null, null))),
            new("edit type template", Put, $"{u}/type-templates/{any}", May.Edit, Json(new ProjectEntityTypeRequest("Matrix template", null, null, null))),
            new("delete type template", Delete, $"{u}/type-templates/{any}", May.Edit),
            new("add type template field", Post, $"{u}/type-templates/{any}/fields", May.Edit, Json(new ProjectEntityFieldRequest("Motto", EntityFieldKind.ShortText))),
            new("edit type template field", Put, $"{u}/type-templates/{any}/fields/{any}", May.Edit, Json(new ProjectEntityFieldRequest("Motto", EntityFieldKind.ShortText))),
            new("delete type template field", Delete, $"{u}/type-templates/{any}/fields/{any}", May.Edit),

            new("cinema sagas", Get, $"{u}/cinema-sagas", May.Read),
            new("create cinema saga", Post, $"{u}/cinema-sagas", May.Edit, Json(new CinemaGroupRequest("Matrix saga", null))),
            new("edit cinema saga", Put, $"{u}/cinema-sagas/{any}", May.Edit, Json(new CinemaGroupRequest("Matrix saga", null))),
            new("delete cinema saga", Delete, $"{u}/cinema-sagas/{any}", May.Edit),
            new("move cinema saga", Post, $"{u}/cinema-sagas/{any}/move", May.Edit, Json(new CinemaPlaceRequest(0))),
            new("create cinema phase", Post, $"{u}/cinema-sagas/{any}/phases", May.Edit, Json(new CinemaGroupRequest("Matrix phase", null))),
            new("edit cinema phase", Put, $"{u}/cinema-sagas/{any}/phases/{any}", May.Edit, Json(new CinemaGroupRequest("Matrix phase", null))),
            new("delete cinema phase", Delete, $"{u}/cinema-sagas/{any}/phases/{any}", May.Edit),
            new("move cinema phase", Post, $"{u}/cinema-sagas/{any}/phases/{any}/move", May.Edit, Json(new CinemaPlaceRequest(0))),
            new("add cinema phase member", Post, $"{u}/cinema-sagas/{any}/phases/{any}/members", May.Edit, Json(new CinemaMemberRequest(any))),
            new("remove cinema phase member", Delete, $"{u}/cinema-sagas/{any}/phases/{any}/members/{any}", May.Edit),
            new("move cinema phase member", Post, $"{u}/cinema-sagas/{any}/phases/{any}/members/{any}/move", May.Edit, Json(new CinemaPlaceRequest(0))),

            new("image original", Get, $"{e}/image/{w.Image.AssetId}/original", May.Read),
            new("image thumbnail", Get, $"{e}/image/{w.Image.AssetId}/thumbnail/{w.Image.ThumbnailId}", May.Read),
            new("image display", Get, $"{e}/image/{w.Image.AssetId}/display", May.Read),
            new("upload image", Put, $"{e}/image", May.Edit, PngForm),
            new("reframe image", Put, $"{e}/image/thumbnail", May.Edit, Json(new EntityThumbnailRequest(w.Image.AssetId, null))),
            new("remove image", Delete, $"{e}/image", May.Edit),
            new("field picture original", Get, $"{e}/field-images/{any}/{any}/original", May.Read),
            new("field picture crop", Get, $"{e}/field-images/{any}/{any}/crop/{any}", May.Read),
            new("upload field picture", Put, $"{e}/field-images/{any}", May.Edit, PngForm),
            new("recrop field picture", Put, $"{e}/field-images/{any}/crop", May.Edit, Json(new FieldImageCropRequest(any, null))),
            new("remove field picture", Delete, $"{e}/field-images/{any}", May.Edit),
            new("track field audio", Get, $"{e}/field-audio/{any}/{any}", May.Read),
            new("upload field audio", Put, $"{e}/field-audio/{any}", May.Edit, PngForm),
            new("remove field audio", Delete, $"{e}/field-audio/{any}", May.Edit),

            new("article", Get, $"{e}/article", May.Read),
            new("save article", Put, $"{e}/article", May.Edit, Json(new EntityArticleRequest(ArticleTestClient.Doc("Changed."), null))),
            new("article history", Get, $"{e}/article/revisions", May.Edit),
            new("article version", Get, $"{e}/article/revisions/{w.ArticleRevision}", May.Edit),
            new("restore article version", Post, $"{e}/article/revisions/{w.ArticleRevision}/restore", May.Edit, Json(new EntityArticleRestoreRequest(null))),

            new("progression", Get, $"{e}/progression", May.Read),
            new("save progression", Put, $"{e}/progression", May.Edit, Json(new ProgressionRequest([], 0))),
            new("progression history", Get, $"{e}/progression/revisions", May.Edit),
            new("progression version", Get, $"{e}/progression/revisions/{w.ProgressionRevision}", May.Edit),
            new("restore progression version", Post, $"{e}/progression/revisions/{w.ProgressionRevision}/restore", May.Edit, Json(new ProgressionRestoreRequest(1))),
            new("appearance picture original", Get, $"{e}/appearances/{w.Appearance}/images/{w.AppearanceImage}/original", May.Read),
            new("appearance picture thumbnail", Get, $"{e}/appearances/{w.Appearance}/images/{w.AppearanceImage}/thumbnail", May.Read),
            new("appearance picture display", Get, $"{e}/appearances/{w.Appearance}/images/{w.AppearanceImage}/display", May.Read),
            new("add appearance picture", Put, $"{e}/appearances/{w.Appearance}/images", May.Edit, PngForm),
            new("order appearance pictures", Put, $"{e}/appearances/{w.Appearance}/images/order", May.Edit, Json(new AppearanceImageOrderRequest([w.AppearanceImage]))),
            new("remove appearance picture", Delete, $"{e}/appearances/{w.Appearance}/images/{w.AppearanceImage}", May.Edit),

            new("entry history", Get, $"{e}/revisions", May.Edit),
            new("entry version", Get, $"{e}/revisions/{w.EntryRevision}", May.Edit),
            new("restore entry version", Post, $"{e}/revisions/{w.EntryRevision}/restore", May.Edit),

            // ---------- Relationships, family, timeline, chronology ----------
            new("entry relationships", Get, $"{e}/relationships", May.Read),
            new("relationship", Get, $"{u}/relationships/{w.Relationship}", May.Read),
            new("create relationship", Post, $"{u}/relationships", May.Edit, Json(new RelationshipRequest(w.Kind, w.Other, w.Entry, CanonStatus.Canon, null, null, null))),
            new("edit relationship", Put, $"{u}/relationships/{w.Relationship}", May.Edit, Json(new RelationshipRequest(w.Kind, w.Entry, w.Other, CanonStatus.Canon, null, null, "Edited"))),
            new("delete relationship", Delete, $"{u}/relationships/{w.Relationship}", May.Edit),
            new("relation kinds", Get, $"{u}/relationship-types", May.Read),
            new("create kind", Post, $"{u}/relationship-types", May.Edit, Json(new RelationshipTypeRequest("Rival of", null, true, null, null))),
            new("edit kind", Put, $"{u}/relationship-types/{w.Kind}", May.Edit, Json(new RelationshipTypeRequest("Bound to", null, true, null, null))),
            new("delete kind", Delete, $"{u}/relationship-types/{any}", May.Edit),
            new("family tree", Get, $"{u}/family-tree/{w.Entry}", May.Read),
            new("family discovery", Get, $"{u}/family-tree/families", May.Read),

            new("timeline", Get, $"{u}/timeline", May.Read),
            new("timeline items", Get, $"{u}/timeline/items", May.Read),
            new("moment", Get, $"{u}/timeline/{w.Moment}", May.Read),
            new("create moment", Post, $"{u}/timeline", May.Edit, Json(RuleValidationTestClient.Moment("Another flood", null))),
            new("edit moment", Put, $"{u}/timeline/{w.Moment}", May.Edit, Json(RuleValidationTestClient.Moment("The great flood", null))),
            new("delete moment", Delete, $"{u}/timeline/{w.Moment}", May.Edit),
            new("chronology", Get, $"{u}/chronology", May.Read),
            new("edit chronology", Put, $"{u}/chronology", May.Edit, Json(new ChronologyRequest([new ChronologyEraRequest(null, "Age of Ash", "AA", ChronologyEraDirection.Ascending, ChronologyLabelPosition.BeforeYear)]))),
            new("save calendar", Put, $"{u}/chronology/calendar", May.Edit, Json(new ChronologyCalendarRequest([new ChronologyCalendarMonthRequest(null, "Frostwane", null, 42)]))),
            new("remove calendar", Delete, $"{u}/chronology/calendar", May.Edit),

            // ---------- World rules, validation, Canon, search ----------
            new("world rules", Get, $"{u}/world-rules", May.Read),
            new("world rule", Get, $"{u}/world-rules/{w.Rule}", May.Read),
            new("create rule", Post, $"{u}/world-rules", May.Edit, Json(new WorldRuleRequest("Salt binds", null, null))),
            new("edit rule", Put, $"{u}/world-rules/{w.Rule}", May.Edit, Json(new WorldRuleRequest("Tides keep count", "Edited", null))),
            new("trash rule", Delete, $"{u}/world-rules/{w.Rule}", May.Edit),
            // World Logic (ADR 0072): Systems, reusable rule definitions and the list that reads both kinds.
            new("systems", Get, $"{u}/systems", May.Read),
            new("system", Get, $"{u}/systems/{w.LoreSystem}", May.Read),
            new("create system", Post, $"{u}/systems", May.Edit, Json(new SystemRequest("Runeforging", "Metal."))),
            new("edit system", Put, $"{u}/systems/{any}", May.Edit, Json(new SystemRequest("Runeforging", "Edited.", null, 1))),
            new("delete system", Delete, $"{u}/systems/{any}", May.Edit),
            new("system revisions", Get, $"{u}/systems/{w.LoreSystem}/revisions", May.Read),
            new("link system rule", Put, $"{u}/systems/{any}/rules/{any}", May.Edit),
            new("unlink system rule", Delete, $"{u}/systems/{any}/rules/{any}", May.Edit),
            new("system machine", Get, $"{u}/systems/{w.LoreSystem}/machine", May.Read),
            new("save system machine", Put, $"{u}/systems/{any}/machine", May.Edit, Json(new SystemMachineRequest(1, null, [], [], 1))),
            new("try an entry on a system machine", Post, $"{u}/systems/{w.LoreSystem}/machine/evaluate/{w.Entry}", May.Read),
            new("rule definitions", Get, $"{u}/system-rules", May.Read),
            new("rule definition", Get, $"{u}/system-rules/{w.RuleDefinition}", May.Read),
            new("create rule definition", Post, $"{u}/system-rules", May.Edit, Json(new SystemRuleRequest("Age of majority", "Sixteen."))),
            new("edit rule definition", Put, $"{u}/system-rules/{any}", May.Edit, Json(new SystemRuleRequest("Age of majority", "Edited.", null, null, null, null, 1))),
            new("delete rule definition", Delete, $"{u}/system-rules/{any}", May.Edit),
            new("rule definition revisions", Get, $"{u}/system-rules/{w.RuleDefinition}/revisions", May.Read),
            new("evaluate rule definition", Post, $"{u}/system-rules/{w.RuleDefinition}/evaluate", May.Read),
            new("world logic rules", Get, $"{u}/world-logic/rules", May.Read),
            new("world logic findings", Get, $"{u}/world-logic/findings", May.Read),
            new("world logic finding", Get, $"{u}/world-logic/findings/{any}", May.Read),
            new("sweep world logic", Post, $"{u}/world-logic/findings/evaluate", May.Edit),
            new("review world logic finding", Post, $"{u}/world-logic/findings/{any}/review", May.Edit),
            new("dismiss world logic finding", Post, $"{u}/world-logic/findings/{any}/dismiss", May.Edit),
            new("resolve world logic finding", Post, $"{u}/world-logic/findings/{any}/resolve", May.Edit),
            new("semantic findings", Get, $"{u}/world-logic/semantic-findings", May.Read),
            new("semantic finding", Get, $"{u}/world-logic/semantic-findings/{any}", May.Read),
            new("accept semantic finding", Post, $"{u}/world-logic/semantic-findings/{any}/accept", May.Edit),
            new("dismiss semantic finding", Post, $"{u}/world-logic/semantic-findings/{any}/dismiss", May.Edit),

            new("validation terms", Get, $"{u}/validation-terms", May.Read),
            new("create term", Post, $"{u}/validation-terms", May.Edit, Json(new ValidationTermRequest(ValidationTermKind.EventKind, "Abdication"))),
            new("rename term", Put, $"{u}/validation-terms/{w.Term}", May.Edit, Json(new ValidationTermRenameRequest("Crowning"))),
            new("delete term", Delete, $"{u}/validation-terms/{w.Term}", May.Edit),
            new("canon findings", Get, $"{u}/canon-conflicts", May.Read),
            new("canon finding", Get, $"{u}/canon-conflicts/{any}", May.Read),
            new("evaluate canon", Post, $"{u}/canon-conflicts/evaluate", May.Edit),
            new("dismiss finding", Post, $"{u}/canon-conflicts/{any}/dismiss", May.Edit),
            new("reopen finding", Post, $"{u}/canon-conflicts/{any}/reopen", May.Edit),
            new("search", Get, $"{u}/search?q=Ember", May.Read),
            new("mcp connect info", Get, $"{u}/mcp", May.Read),

            // ---------- Pending AI Changes (ADR 0047): ids the gate passes are random, so past it a member is told it is not there ----------
            new("ai change", Get, $"{u}/ai-changes/{any}", May.Read),
            new("edit ai change", Put, $"{u}/ai-changes/{any}/operations/{any}", May.Edit, Json(new LorEvolve.Api.Features.AiChanges.AiChangeEditRequest(1, new(Name: "x")))),
            new("approve ai change", Post, $"{u}/ai-changes/{any}/approve", May.Edit, Json(new LorEvolve.Api.Features.AiChanges.AiChangeApproveRequest(1, [any], any))),
            new("ai change approval progress", Get, $"{u}/ai-changes/{any}/approve/{any}/progress", May.Edit),
            new("reject ai change", Post, $"{u}/ai-changes/{any}/reject", May.Read, Json(new LorEvolve.Api.Features.AiChanges.AiChangeRejectRequest(null, true))),
            new("hand over ai change picture", Put, $"{u}/ai-changes/{any}/operations/{any}/media", May.Edit, PngForm),
            new("preview ai change picture", Get, $"{u}/ai-changes/{any}/operations/{any}/media/thumbnail", May.Read),
            new("preview ai change original", Get, $"{u}/ai-changes/{any}/operations/{any}/media/original", May.Read),

            // ---------- Stories ----------
            new("stories", Get, $"{u}/stories", May.Read),
            new("story", Get, s, May.Read),
            new("create story", Post, $"{u}/stories", May.Edit, Json(new StoryRequest("Second book", null, StoryStatus.Planning))),
            new("order stories", Put, $"{u}/stories/order", May.Edit, Json(new StoryOrderRequest([w.Story]))),
            new("edit story", Put, s, May.Edit, Json(new StoryRequest("The drowned heir", "Edited", StoryStatus.Drafting))),
            new("trash story", Delete, s, May.Edit),
            new("story cover", Get, $"{s}/cover", May.Read),
            new("upload story cover", Put, $"{s}/cover", May.Edit, PngForm),
            new("reframe story cover", Put, $"{s}/cover/card", May.Edit, Json(new UniverseArtworkCardRequest(any, null))),
            new("remove story cover", Delete, $"{s}/cover", May.Edit),
            new("story cover original", Get, $"{s}/cover/{any}/original", May.Read),
            new("story cover card", Get, $"{s}/cover/{any}/card/{any}", May.Read),
            new("order projects", Put, $"{u}/projects/order", May.Edit, Json(new ProjectOrderRequest(ProjectKind.Game, []))),
            new("chapters", Get, $"{s}/chapters", May.Read),
            new("chapter", Get, $"{s}/chapters/{w.Chapter}", May.Read),
            new("create chapter", Post, $"{s}/chapters", May.Edit, Json(new ChapterRequest("High water", null, null))),
            new("order chapters", Put, $"{s}/chapters/order", May.Edit, Json(new ChapterOrderRequest([w.Chapter]))),
            new("edit chapter", Put, $"{s}/chapters/{w.Chapter}", May.Edit, Json(new ChapterRequest("Low tide", null, null))),
            new("trash chapter", Delete, $"{s}/chapters/{w.Chapter}", May.Edit),
            new("scenes", Get, $"{s}/scenes", May.Read),
            new("scene", Get, scene, May.Read),
            new("create scene", Post, $"{s}/scenes", May.Edit, Json(new SceneRequest("The gate", null, null, null, null, null))),
            new("order scenes", Put, $"{s}/scenes/order", May.Edit, Json(new SceneOrderRequest([w.Scene], w.Chapter))),
            new("edit scene", Put, scene, May.Edit, Json(new SceneRequest("The causeway", "Edited", null, null, null, null, w.Chapter))),
            new("move scene", Put, $"{scene}/position", May.Edit, Json(new ScenePositionRequest(null, 0))),
            new("trash scene", Delete, scene, May.Edit),
            new("manuscript", Get, $"{scene}/manuscript", May.Read),
            new("save manuscript", Put, $"{scene}/manuscript", May.Edit, Json(new SceneManuscriptRequest("Edited prose.", null))),
            new("manuscript history", Get, $"{scene}/manuscript/revisions", May.Edit),
            new("manuscript version", Get, $"{scene}/manuscript/revisions/{w.ManuscriptRevision}", May.Edit),
            new("restore manuscript version", Post, $"{scene}/manuscript/revisions/{w.ManuscriptRevision}/restore", May.Edit, Json(new SceneManuscriptRestoreRequest(null))),
            new("arcs", Get, $"{s}/plot-arcs", May.Read),
            new("arc", Get, $"{s}/plot-arcs/{w.Arc}", May.Read),
            new("create arc", Post, $"{s}/plot-arcs", May.Edit, Json(new PlotArcRequest("Revenge", null, null))),
            new("order arcs", Put, $"{s}/plot-arcs/order", May.Edit, Json(new PlotArcOrderRequest([w.Arc]))),
            new("edit arc", Put, $"{s}/plot-arcs/{w.Arc}", May.Edit, Json(new PlotArcRequest("Inheritance", "Edited", null))),
            new("trash arc", Delete, $"{s}/plot-arcs/{w.Arc}", May.Edit),
            new("move chapter to arc", Put, $"{s}/chapters/{w.Chapter}/arc", May.Edit, Json(new ChapterArcRequest(null))),

            // ---------- Trash ----------
            new("trash", Get, t, May.Edit), .. SelectionCalls(u, t), .. TypeRecoveryCalls(t, w),
            new("restore entry", Post, $"{t}/{w.Trash.Entry}/restore", May.Edit),
            new("restore story", Post, $"{t}/stories/{w.Trash.Story}/restore", May.Edit),
            new("restore chapter", Post, $"{t}/chapters/{w.Trash.Chapter}/restore", May.Edit),
            new("restore scene", Post, $"{t}/scenes/{w.Trash.Scene}/restore", May.Edit),
            new("restore arc", Post, $"{t}/plot-arcs/{w.Trash.Arc}/restore", May.Edit),
            new("restore rule", Post, $"{t}/world-rules/{w.Trash.Rule}/restore", May.Edit),
            new("restore relationship", Post, $"{t}/relationships/{w.Trash.Relationship}/restore", May.Edit),
            new("restore moment", Post, $"{t}/timeline/{w.Trash.Moment}/restore", May.Edit),
            new("erase entry", Delete, $"{t}/{w.Trash.Entry}", May.Own),
            new("erase story", Delete, $"{t}/stories/{w.Trash.Story}", May.Own),
            new("erase chapter", Delete, $"{t}/chapters/{w.Trash.Chapter}", May.Own),
            new("erase scene", Delete, $"{t}/scenes/{w.Trash.Scene}", May.Own),
            new("erase arc", Delete, $"{t}/plot-arcs/{w.Trash.Arc}", May.Own),
            new("erase rule", Delete, $"{t}/world-rules/{w.Trash.Rule}", May.Own),
            new("erase relationship", Delete, $"{t}/relationships/{w.Trash.Relationship}", May.Own),
            new("erase moment", Delete, $"{t}/timeline/{w.Trash.Moment}", May.Own),
            new("erase in bulk", Post, $"{t}/bulk-delete", May.Own, Json(new BulkTrashDeleteRequest(
            [
                new TrashSelection(TrashItemKind.Entry, w.Trash.Entry),
                new TrashSelection(TrashItemKind.Story, w.Trash.Story),
                new TrashSelection(TrashItemKind.WorldRule, w.Trash.Rule),
            ]))),

            // ---------- Publishing ----------
            new("publication", Get, $"{u}/publication", May.Own),
            new("selected lore", Get, $"{u}/publication/selected-lore", May.Own),
            new("publish everything preview", Get, $"{u}/publication/everything", May.Own),
            new("publish everything", Post, $"{u}/publication/everything", May.Own),
            new("save publication", Put, $"{u}/publication", May.Own, Json(new PublicationDetailsRequest("A drowned coast.", null, null))),
            new("publish universe", Post, $"{u}/publish", May.Own),
            new("unpublish universe", Post, $"{u}/unpublish", May.Own),
            new("entry publication", Get, $"{e}/publication", May.Own),
            new("publish entry", Post, $"{e}/publish", May.Own),
            new("unpublish entry", Post, $"{e}/unpublish", May.Own),
            new("story publication", Get, $"{s}/publication", May.Own),
            new("save story publication", Put, $"{s}/publication", May.Own, Json(new StoryPublicationRequest("A summary."))),
            new("publish story", Post, $"{s}/publish", May.Own),
            new("unpublish story", Post, $"{s}/unpublish", May.Own),
            new("publish scene", Post, $"{scene}/publish", May.Own),
            new("unpublish scene", Post, $"{scene}/unpublish", May.Own),
            new("publish manuscript", Post, $"{scene}/manuscript/publish", May.Own),
            new("unpublish manuscript", Post, $"{scene}/manuscript/unpublish", May.Own),
            new("publish arc", Post, $"{s}/plot-arcs/{w.Arc}/publish", May.Own),
            new("unpublish arc", Post, $"{s}/plot-arcs/{w.Arc}/unpublish", May.Own),
            new("artwork", Get, $"{u}/artwork", May.Own),
            new("upload artwork", Put, $"{u}/artwork", May.Own, PngForm),
            new("reframe artwork", Put, $"{u}/artwork/card", May.Own, Json(new UniverseArtworkCardRequest(any, null))),
            new("remove artwork", Delete, $"{u}/artwork", May.Own),
            new("artwork original", Get, $"{u}/artwork/{any}/original", May.Own),
            new("artwork card", Get, $"{u}/artwork/{any}/card/{any}", May.Own),

            // ---------- Backup ----------
            new("export", Get, $"{u}/export", May.Own),
            new("readable export", Get, $"{u}/export/readable", May.Own),

            // ---------- Manuscript mentions (issue 31) ----------
            new("lore references", Get, $"{u}/lore-references?ids={w.Entry}", May.Read),

            // ---------- Knowledge records (issue 15) ----------
            new("knowledge", Get, $"{u}/knowledge", May.Read),
            new("add knowledge", Post, $"{u}/knowledge", May.Edit, Json(new KnowledgeRecordRequest(w.Entry, null, "Knows the tide.", w.Scene, false))),
            new("edit knowledge", Put, $"{u}/knowledge/{any}", May.Edit, Json(new KnowledgeRecordRequest(w.Entry, null, "Knows the tide.", w.Scene, false))),
            new("remove knowledge", Delete, $"{u}/knowledge/{any}", May.Edit),

            // ---------- Maps (issue 52, ADR 0060) ----------
            new("maps", Get, $"{u}/maps", May.Read),
            new("create map", Post, $"{u}/maps", May.Edit, () => MapTestClient.MapForm("Matrix map", RestoreTestClient.Png(64, 64))),
            new("map", Get, $"{u}/maps/{any}", May.Read),
            new("edit map details", Put, $"{u}/maps/{any}", May.Edit, Json(new MapDetailsRequest("Renamed", null, 1))),
            new("delete map", Delete, $"{u}/maps/{any}", May.Edit),
            new("replace map picture", Put, $"{u}/maps/{any}/image", May.Edit, () => MapTestClient.ReplaceForm(RestoreTestClient.Png(64, 64), "keep")),
            new("map picture original", Get, $"{u}/maps/{any}/image/{any}/original", May.Read),
            new("map picture display", Get, $"{u}/maps/{any}/image/{any}/display", May.Read),
            new("add pin", Post, $"{u}/maps/{any}/pins", May.Edit, Json(new MapPinRequest("Pin", null, 0.5, 0.5, null))),
            new("edit pin", Put, $"{u}/maps/{any}/pins/{any}", May.Edit, Json(new MapPinRequest("Pin", null, 0.5, 0.5, null))),
            new("remove pin", Delete, $"{u}/maps/{any}/pins/{any}", May.Edit),
            new("entry map pins", Get, $"{e}/map-pins", May.Read),
            new("set map calibration", Put, $"{u}/maps/{any}/calibration", May.Edit, Json(new MapCalibrationRequest(0.1, 0.5, 0.9, 0.5, 10, "km"))),
            new("remove map calibration", Delete, $"{u}/maps/{any}/calibration", May.Edit),

            // ---------- Private notes (issue 23) ----------
            new("entry private note", Get, $"{e}/private-note", May.Own),
            new("save private note", Put, $"{e}/private-note", May.Own, Json(new EntityPrivateNoteRequest("For my eyes.", 0))),

            // ---------- Review comments (043) ----------
            new("entry comments", Get, $"{e}/comments", May.Read),
            new("comment on entry", Post, $"{e}/comments", May.Comment, Json(new CommentRequest("A note."))),
            new("story comments", Get, $"{s}/comments", May.Read),
            new("comment on story", Post, $"{s}/comments", May.Comment, Json(new CommentRequest("A note."))),
            new("scene comments", Get, $"{scene}/comments", May.Read),
            new("comment on scene", Post, $"{scene}/comments", May.Comment, Json(new CommentRequest("A note."))),
            new("reply to thread", Post, $"{u}/comment-threads/{any}/replies", May.Comment, Json(new CommentRequest("A reply."))),
            new("resolve thread", Post, $"{u}/comment-threads/{any}/resolve", May.Edit),
            new("reopen thread", Post, $"{u}/comment-threads/{any}/reopen", May.Edit),

            // ---------- Suggested changes (045) ----------
            new("entry suggestions", Get, $"{e}/suggestions", May.Read),
            new("suggest entry changes", Post, $"{e}/suggestions", May.Comment, Json(entry)),
            new("story suggestions", Get, $"{s}/suggestions", May.Read),
            new("suggest story changes", Post, $"{s}/suggestions", May.Comment, Json(new StoryRequest("Retitled", null, StoryStatus.Drafting, 1))),
            new("scene suggestions", Get, $"{scene}/suggestions", May.Read),
            new("suggest scene changes", Post, $"{scene}/suggestions", May.Comment, Json(new SceneRequest("Retitled", null, null, null, null, null, w.Chapter, 1))),
            new("accept suggestion", Post, $"{u}/suggestions/{any}/accept", May.Edit),
            new("reject suggestion", Post, $"{u}/suggestions/{any}/reject", May.Edit),

            // ---------- Comic story arcs and events (#296) ----------
            new("comic collections", Get, $"{u}/comic-collections", May.Read),
            new("create comic collection", Post, $"{u}/comic-collections", May.Edit, Json(new ComicCollectionRequest("event", "Insert a name", null))),
            new("update comic collection", Put, $"{u}/comic-collections/{any}", May.Edit, Json(new ComicCollectionRequest(null, "Insert a name", null, 1))),
            new("delete comic collection", Delete, $"{u}/comic-collections/{any}", May.Edit),
            new("move comic collection", Post, $"{u}/comic-collections/{any}/move", May.Edit, Json(new ComicPlaceRequest(0))),
            new("add comic entry", Post, $"{u}/comic-collections/{any}/entries", May.Edit, Json(new ComicEntryRequest(Guid.NewGuid()))),
            new("remove comic entry", Delete, $"{u}/comic-collections/{any}/entries/{any}", May.Edit),
            new("move comic entry", Post, $"{u}/comic-collections/{any}/entries/{any}/move", May.Edit, Json(new ComicPlaceRequest(0))),

            // ---------- Collaborators (030) ----------
            new("collaborators", Get, $"{u}/collaborators", May.Own),
            new("change collaborator role", Put, $"{u}/collaborators/{w.EditorId}", May.Own, Json(new CollaboratorRoleRequest(UniverseRole.Viewer))),
            new("remove collaborator", Delete, $"{u}/collaborators/{w.ViewerId}", May.Own),
            new("invite", Post, $"{u}/invitations", May.Own, Json(new InvitationRequest("someone-new@example.test", UniverseRole.Editor))),
            new("change invitation role", Put, $"{u}/invitations/{any}", May.Own, Json(new CollaboratorRoleRequest(UniverseRole.Viewer))),
            new("revoke invitation", Delete, $"{u}/invitations/{any}", May.Own),
        ];
    }

    private static bool Allowed(May may, Who who) => may switch
    {
        May.Read => who is Who.Owner or Who.Editor or Who.Reviewer or Who.Viewer,
        May.Comment => who is Who.Owner or Who.Editor or Who.Reviewer,
        May.Edit => who is Who.Owner or Who.Editor,
        _ => who is Who.Owner,
    };

    [Fact]
    public async Task Every_member_lacking_a_capability_is_refused_with_403_and_nothing_changes()
    {
        var w = await NewSharedWorld(_factory, "matrixdeny");
        var before = await Fingerprint(w);
        var refused = 0;

        foreach (var call in Catalog(w))
        {
            foreach (var who in new[] { Who.Editor, Who.Reviewer, Who.Viewer })
            {
                if (Allowed(call.May, who))
                {
                    continue;
                }

                await AssertDenied(await w.Client(who).SendAsync(call.Request(call.Path)), $"{who}: {call.Name}");
                refused++;
            }
        }

        // 64 Edit routes refused to two roles, 39 owner-only routes to three; the count catches a catalog that silently shrank.
        Assert.True(refused > 150, $"Only {refused} refusals were exercised.");
        Assert.Equal(before, await Fingerprint(w));
    }

    [Fact]
    public async Task An_outsider_gets_the_same_404_as_a_universe_that_does_not_exist_on_every_route()
    {
        var w = await NewSharedWorld(_factory, "matrixout");
        var before = await Fingerprint(w);
        var missing = $"/api/universes/{Guid.NewGuid()}";

        foreach (var call in Catalog(w))
        {
            var foreign = await w.Outsider.SendAsync(call.Request(call.Path));
            var nowhere = await w.Outsider.SendAsync(call.Request(call.Path.Replace($"/api/universes/{w.U}", missing, StringComparison.Ordinal)));

            await AssertHidden(foreign, $"outsider: {call.Name}");
            await AssertHidden(nowhere, $"missing: {call.Name}");
            Assert.Equal(await nowhere.Content.ReadAsStringAsync(), await foreign.Content.ReadAsStringAsync());
        }

        Assert.Equal(before, await Fingerprint(w));
    }

    [Fact]
    public async Task Every_member_reads_the_live_universe_and_only_editors_read_history_and_trash()
    {
        var w = await NewSharedWorld(_factory, "matrixread");

        foreach (var call in Catalog(w).Where(call => call.Method == HttpMethod.Get && call.May != May.Own))
        {
            foreach (var who in Members.Where(who => Allowed(call.May, who)))
            {
                var response = await w.Client(who).SendAsync(call.Request(call.Path));

                // A finding id is random: past the gate, a member is told it is not there - the same as the owner is.
                var expected = call.Name is "type template" or "canon finding" or "world logic finding" or "semantic finding" or "ai change" or "map" or "map picture original" or "map picture display" or "field picture original" or "field picture crop" or "track field audio" or "preview ai change picture" or "preview ai change original" or "ai change approval progress"
                    or "story cover original" or "story cover card"
                    ? HttpStatusCode.NotFound
                    : call.Name is "story cover" ? HttpStatusCode.NoContent : HttpStatusCode.OK;
                Assert.True(response.StatusCode == expected, $"{who}: {call.Name} answered {(int)response.StatusCode}");
            }
        }
    }

    [Fact]
    public async Task Every_universe_route_is_in_the_catalog()
    {
        var w = await NewSharedWorld(_factory, "matrixall");
        // Every route template under a universe, as it is registered: the catalog must name at least as many.
        var registered = new HashSet<string>();
        var dataSource = _factory.Services.GetServices<Microsoft.AspNetCore.Routing.EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>();
        foreach (var endpoint in dataSource)
        {
            var template = endpoint.RoutePattern.RawText ?? "";
            if (!template.StartsWith("/api/universes/{", StringComparison.Ordinal))
            {
                continue;
            }

            var methods = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()?.HttpMethods ?? [];
            foreach (var method in methods)
            {
                registered.Add($"{method} {Normalize(template)}");
            }
        }

        var catalogued = Catalog(w)
            .Select(call => $"{call.Method.Method} {Normalize(Shape(call.Path))}")
            .ToHashSet();

        Assert.True(registered.Count > 140, $"Only {registered.Count} universe routes were found registered.");
        Assert.Empty(registered.Except(catalogued).Order());
    }

    // ---------- Reading the result ----------

    /// <summary>A path with its ids replaced by a placeholder, as a route template is once its parameter names are.</summary>
    private static string Shape(string path)
    {
        var withoutQuery = path.Split('?')[0];
        return string.Join('/', withoutQuery.Split('/').Select(part => Guid.TryParse(part, out _) ? "{}" : part));
    }

    private static string Normalize(string template) =>
        System.Text.RegularExpressions.Regex.Replace(template.TrimEnd('/'), @"\{[^}]*\}", "{}");

    /// <summary>What a refused request could have changed, read straight from the database.</summary>
    private async Task<string> Fingerprint(SharedWorld w)
    {
        var parts = new List<object?>();
        await WithDb(_factory, async db =>
        {
            var u = w.U;
            var universe = await db.Universes.AsNoTracking().SingleAsync(row => row.Id == u);
            parts.AddRange([universe.Name, universe.Description, universe.AccentColor, universe.IsArchived, universe.Visibility,
                universe.PublicSummary, universe.UpdatedAt]);
            parts.Add(await db.Entities.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.Entities.CountAsync(row => row.UniverseId == u && row.DeletedAt != null));
            parts.Add(await db.Entities.Where(row => row.UniverseId == u).MaxAsync(row => row.UpdatedAt));
            parts.Add(await db.Entities.CountAsync(row => row.UniverseId == u && row.Visibility != ContentVisibility.Private));
            parts.Add(await db.EntityTypes.CountAsync(row => row.UniverseId == u));
            parts.Add(string.Join(",", await db.EntityTypes.Where(row => row.UniverseId == u).OrderBy(row => row.Id).Select(row => row.Name + row.DisplayOrder).ToListAsync()));
            parts.Add(await db.EntityFieldDefinitions.CountAsync(row => row.EntityType!.UniverseId == u));
            parts.Add(string.Join(",", await db.EntityTypeGroups.Where(row => row.UniverseId == u).OrderBy(row => row.Id).Select(row => row.Name + row.Members.Count + row.FamilyTreeEnabled).ToListAsync()));
            parts.Add(await db.EntityImages.CountAsync(row => row.Entity!.UniverseId == u));
            parts.Add(await db.EntityArticleRevisions.CountAsync(row => row.Entity!.UniverseId == u));
            parts.Add(await db.EntityRevisions.CountAsync(row => row.Entity!.UniverseId == u));
            parts.Add(await db.Relationships.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.RelationshipTypes.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.TimelineEntries.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.ChronologyEras.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.WorldRules.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.WorldRules.CountAsync(row => row.UniverseId == u && row.DeletedAt != null));
            parts.Add(await db.ValidationTerms.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.CanonConflicts.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.Stories.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.Stories.CountAsync(row => row.UniverseId == u && row.DeletedAt != null));
            parts.Add(await db.Stories.CountAsync(row => row.UniverseId == u && row.Visibility != ContentVisibility.Private));
            parts.Add(await db.Chapters.CountAsync(row => row.Story!.UniverseId == u && row.DeletedAt == null));
            parts.Add(await db.Scenes.CountAsync(row => row.Story!.UniverseId == u && row.DeletedAt == null));
            parts.Add(await db.SceneManuscriptRevisions.CountAsync(row => row.Scene!.Story!.UniverseId == u));
            parts.Add(await db.PlotArcs.CountAsync(row => row.Story!.UniverseId == u && row.DeletedAt == null));
            parts.Add(await db.ChapterArcs.CountAsync(row => row.Chapter!.Story!.UniverseId == u));
            parts.Add(await db.SceneBeats.CountAsync(row => row.Scene!.Story!.UniverseId == u));
            parts.Add(await db.UniverseArtworks.CountAsync(row => row.UniverseId == u));
            parts.Add(await db.UniverseMemberships.CountAsync(row => row.UniverseId == u));
            var threads = db.CommentThreads.Where(row => row.Entity!.UniverseId == u || row.Story!.UniverseId == u || row.Scene!.Story!.UniverseId == u);
            parts.Add(await threads.CountAsync());
            parts.Add(await threads.CountAsync(row => row.ResolvedAt != null));
            parts.Add(await threads.SelectMany(row => row.Comments).CountAsync());
            var suggestions = db.SuggestedChanges.Where(row => row.Entity!.UniverseId == u || row.Story!.UniverseId == u || row.Scene!.Story!.UniverseId == u);
            parts.Add(await suggestions.CountAsync());
            parts.Add(await suggestions.CountAsync(row => row.ResolvedAt != null));
        });

        return string.Join("|", parts);
    }
}

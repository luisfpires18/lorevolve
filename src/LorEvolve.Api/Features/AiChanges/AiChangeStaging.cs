using System.Text.RegularExpressions;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Timeline;
using LorEvolve.Api.Features.Universes;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.AiChanges;

/// <summary>
/// Where a submission came from, as the server knows it: never anything the AI said about itself. <paramref name="SchemaAllowed"/>:
/// this entry point may stage schema definitions (ADR 0062) - an MCP
/// connection the person explicitly allowed to propose schema.
/// </summary>
internal sealed record AiChangeOrigin(AiChangeSource Source, Guid? McpConnectionId = null, string? ClientName = null, bool SchemaAllowed = false);

/// <summary>One problem with a submission: which change (by its place and its id, when it has them), and what is wrong.</summary>
public sealed record AiChangeStageIssue(int? Index, string? Id, string Code, string Message, string? Field = null);

/// <summary>What staging came to: the stored proposal, or every problem found - and then nothing was stored.</summary>
internal sealed record AiChangeStaged(AiChangeProposal? Proposal, IReadOnlyList<AiChangeStageIssue> Issues);

/// <summary>
/// Stages an AI's submission as a proposal (ADR 0047): the one way either entry point hands LorEvolve changes. All or nothing -
/// every operation is normalised, permitted and checked, and the proposal is stored only when none has a problem; otherwise
/// every problem is returned at once, so the AI can fix them and send it again. Staging writes the proposal and nothing
/// else: no content, no history, no search index.
/// </summary>
internal static partial class AiChangeStaging
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex KeyPattern();

    public static async Task<AiChangeStaged> StageAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        Guid universeId,
        string userId,
        AiChangeOrigin origin,
        AiChangeSubmission? submission,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await AiChangeRetention.SweepAsync(db, now, cancellationToken);

        List<AiChangeStageIssue> issues = [];
        void Whole(string code, string message) => issues.Add(new AiChangeStageIssue(null, null, code, message));

        // The person's role now, in the universe the server named: never one the AI sent.
        var role = await UniverseAccess.RoleAsync(db, universeId, userId, cancellationToken);
        if (role is not { } effective || !AiChangePermissions.MayStageAnything(effective))
        {
            Whole(AiChangeCodes.NotAllowed, "Your role in this universe can only read, so an AI can't propose changes for you here.");
            return new AiChangeStaged(null, issues);
        }

        var inputs = submission?.Operations;
        if (inputs is not { Count: > 0 })
        {
            Whole(AiChangeCodes.Invalid, "Send at least one change.");
            return new AiChangeStaged(null, issues);
        }

        if (inputs.Count > AiChangeLimits.MaxOperations)
        {
            Whole(AiChangeCodes.TooLarge, $"One proposal can hold up to {AiChangeLimits.MaxOperations} changes. This has {inputs.Count}. Split it into smaller proposals.");
            return new AiChangeStaged(null, issues);
        }

        var summary = submission!.Summary?.Trim();
        if (summary is { Length: > AiChangeLimits.SummaryMaxLength })
        {
            Whole(AiChangeCodes.TooLarge, $"Keep the summary under {AiChangeLimits.SummaryMaxLength} characters.");
        }

        var open = await db.AiChangeProposals.CountAsync(
            proposal => proposal.UniverseId == universeId && proposal.ProposedByUserId == userId && proposal.Status == AiChangeProposalStatus.Open,
            cancellationToken);
        if (open >= AiChangeLimits.MaxOpenPerAccount)
        {
            Whole(AiChangeCodes.TooLarge, $"You already have {open} proposals waiting for review in this universe. Approve or reject some of them in LorEvolve first.");
        }

        var works = new List<AiChangeWork>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var key = input?.Id?.Trim();
            void Problem(string code, string message, string? field = null) => issues.Add(new AiChangeStageIssue(index, key, code, message, field));

            if (input is null)
            {
                Problem(AiChangeCodes.Invalid, "This change is empty.");
                continue;
            }

            if (string.IsNullOrEmpty(key) || key.Length > AiChangeLimits.KeyMaxLength || !KeyPattern().IsMatch(key))
            {
                Problem(AiChangeCodes.Invalid, $"Give every change an id of up to {AiChangeLimits.KeyMaxLength} letters, digits, dashes, dots or underscores.", "id");
                continue;
            }

            if (!seen.Add(key))
            {
                Problem(AiChangeCodes.Duplicate, $"Two changes use the id \"{key}\". Give each its own.", "id");
                continue;
            }

            if (Action(input.Action) is not { } action || Resource(input.Resource) is not { } resource)
            {
                Problem(AiChangeCodes.Invalid, "Say what the change does (create, update, remove or reorder) and to what (lore_entry, article, relationship, story, chapter, scene, manuscript, plot_arc, timeline_event, world_rule, idea, lore_type, lore_field or lore_group).");
                continue;
            }

            // Prose has one change: written over the manuscript or article there is, which the first save creates. So has the
            // reckoning: there is always one, plain until periods are named.
            if (resource is AiChangeResource.Manuscript or AiChangeResource.Article or AiChangeResource.Chronology or AiChangeResource.Progression && action == AiChangeAction.Create)
            {
                action = AiChangeAction.Update;
            }

            if (action == AiChangeAction.Remove && resource is AiChangeResource.Manuscript or AiChangeResource.Article or AiChangeResource.Progression
                    or AiChangeResource.SystemRule or AiChangeResource.LoreSystem or AiChangeResource.SystemState or AiChangeResource.SystemTransition)
            {
                Problem(AiChangeCodes.Unsupported, AiChangeText.NoTrash(resource));
                continue;
            }

            if (action == AiChangeAction.Reorder
                && resource is not (AiChangeResource.Chapter or AiChangeResource.Scene or AiChangeResource.PlotArc))
            {
                Problem(AiChangeCodes.Unsupported, "Only a story's chapters or plot arcs and a chapter's scenes have an order to set.");
                continue;
            }

            if (AiChangePermissions.IsSchema(resource) && !origin.SchemaAllowed)
            {
                Problem(AiChangeCodes.NotAllowed, "This connection can't propose types, fields or groups. To allow it, connect the app again in LorEvolve and tick schema changes.");
                continue;
            }

            if (action == AiChangeAction.Remove && AiChangePermissions.IsSchema(resource) && resource != AiChangeResource.LoreField)
            {
                Problem(AiChangeCodes.Unsupported, AiChangeText.NoSchemaRemoval(resource));
                continue;
            }

            // A project's type or field is deleted for good, and only once nothing uses it: there is no Trash for either,
            // so neither is removed through a proposal. The person deletes them in LorEvolve.
            if (action == AiChangeAction.Remove && resource is AiChangeResource.ProjectType or AiChangeResource.ProjectField)
            {
                Problem(AiChangeCodes.Unsupported, "A project's types and fields can't be removed through a proposal. Delete them in LorEvolve.");
                continue;
            }

            if (!AiChangePermissions.MayStage(effective, resource, action))
            {
                Problem(AiChangeCodes.NotAllowed, resource == AiChangeResource.Idea
                    ? "Ideas are the universe owner's own, so only the owner can have an AI propose them."
                    : effective == UniverseRole.Reviewer
                        ? "As a Reviewer, you can only have an AI suggest edits to existing lore entries, stories and scenes."
                        : AiChangePermissions.IsSchema(resource)
                            ? "Only an owner or Editor can have an AI propose types, fields and groups."
                            : "Your role in this universe doesn't allow this change.");
                continue;
            }

            var built = new Builder(db, universeId, userId, key, index, resource, action, input, Problem);
            if (await built.BuildAsync(cancellationToken) is { } work)
            {
                works.Add(work);
            }
        }

        // Definitions and content never share a proposal: content can only use a definition once it exists, so the schema is
        // reviewed and approved first, and the entries are proposed after with the ids it got (ADR 0062).
        if (works.Any(work => AiChangePermissions.IsSchema(work.Resource)) && works.Any(work => !AiChangePermissions.IsSchema(work.Resource)))
        {
            Whole(AiChangeCodes.Unsupported, "Propose types, fields and groups on their own. Once they are approved, read get_change_options for their ids and propose the entries in a second proposal.");
        }

        await new AiChangeChecker(db, universeId, userId).CheckAsync(works, cancellationToken);
        foreach (var work in works)
        {
            // A picture change is staged before its file exists: the person uploads it in LorEvolve afterwards.
            foreach (var issue in work.Issues.Where(issue => issue.Code != AiChangeCodes.AwaitingUpload))
            {
                issues.Add(new AiChangeStageIssue(work.Sequence, work.Key, issue.Code, issue.Message, issue.Field));
            }
        }

        var payload = works.Sum(work => AiChangeJson.Write(work.Proposed).Length + (work.Before is null ? 0 : AiChangeJson.Write(work.Before).Length));
        if (payload > AiChangeLimits.MaxPayloadCharacters)
        {
            Whole(AiChangeCodes.TooLarge, "This proposal is too large to review in one go. Split it into smaller proposals.");
        }

        if (issues.Count > 0)
        {
            return new AiChangeStaged(null, [.. issues.OrderBy(issue => issue.Index ?? -1)]);
        }

        // Every change's id is given here, so a picture for an entry this proposal creates can name it now: the entry is
        // created with its change's id on approval (#466).
        var operationIds = works.ToDictionary(work => work.Key, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var proposal = new AiChangeProposal
        {
            Id = Guid.NewGuid(),
            UniverseId = universeId,
            ProposedByUserId = userId,
            Source = origin.Source,
            McpConnectionId = origin.McpConnectionId,
            ClientName = origin.ClientName is { } name ? name[..Math.Min(name.Length, AiChangeLimits.ClientNameMaxLength)] : null,
            Summary = string.IsNullOrEmpty(summary) ? null : summary,
            Status = AiChangeProposalStatus.Open,
            CreatedAt = now,
            ExpiresAt = now + AiChangeLimits.OpenLifetime,
            Operations =
            [
                .. works.Select(work => new AiChangeOperation
                {
                    Id = operationIds[work.Key],
                    Sequence = work.Sequence,
                    Key = work.Key,
                    Resource = work.Resource,
                    Action = work.Action,
                    TargetId = work.TargetId,
                    BaseVersion = work.BaseVersion,
                    Before = work.Before is null ? null : AiChangeJson.Write(work.Before),
                    Proposed = AiChangeJson.Write(work.Proposed is MediaValues { EntryRef: { } entryKey } media
                        ? media with { EntityId = operationIds[entryKey] }
                        : work.Proposed),
                    DependsOn = AiChangeJson.Write(work.DependsOn),
                    Status = AiChangeOperationStatus.Pending,
                }),
            ],
        };

        db.AiChangeProposals.Add(proposal);
        await db.SaveChangesAsync(cancellationToken);
        return new AiChangeStaged(proposal, []);
    }

    private static AiChangeAction? Action(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "create" => AiChangeAction.Create,
        "update" => AiChangeAction.Update,
        "remove" or "delete" or "trash" => AiChangeAction.Remove,
        "reorder" or "order" => AiChangeAction.Reorder,
        _ => null,
    };

    private static AiChangeResource? Resource(string? text) => text?.Trim().ToLowerInvariant().Replace('-', '_') switch
    {
        "lore_entry" or "lore" or "entry" => AiChangeResource.LoreEntry,
        "progression" or "lore_progression" => AiChangeResource.Progression,
        "image" or "picture" or "media" => AiChangeResource.Media,
        "relationship" => AiChangeResource.Relationship,
        "story" => AiChangeResource.Story,
        "chapter" => AiChangeResource.Chapter,
        "scene" => AiChangeResource.Scene,
        "manuscript" => AiChangeResource.Manuscript,
        "timeline_event" or "timeline_moment" or "moment" => AiChangeResource.TimelineEvent,
        "article" => AiChangeResource.Article,
        "plot_arc" or "arc" => AiChangeResource.PlotArc,
        "world_rule" or "rule" => AiChangeResource.WorldRule,
        "project_entry" or "project_entity" => AiChangeResource.ProjectEntry,
        "system_rule" or "world_logic_rule" => AiChangeResource.SystemRule,
        "system" or "lore_system" or "world_logic_system" => AiChangeResource.LoreSystem,
        "system_state" or "machine_state" => AiChangeResource.SystemState,
        "system_transition" or "machine_transition" => AiChangeResource.SystemTransition,
        "project_type" or "project_entity_type" => AiChangeResource.ProjectType,
        "project_field" or "project_entity_field" => AiChangeResource.ProjectField,
        "idea" => AiChangeResource.Idea,
        "lore_type" or "type" => AiChangeResource.LoreType,
        "lore_field" or "field" or "field_definition" => AiChangeResource.LoreField,
        "lore_group" or "group" or "type_group" or "semantic_group" => AiChangeResource.LoreGroup,
        "relationship_kind" or "relationship_type" or "relation_kind" => AiChangeResource.RelationshipType,
        "chronology" or "calendar" or "date_periods" or "reckoning" => AiChangeResource.Chronology,
        "event_kind" or "method" or "validation_term" or "term" => AiChangeResource.ValidationTerm,
        _ => null,
    };

    /// <summary>
    /// One operation's values from the AI's input: a create's from the input alone; an update's as the stored form with
    /// only what the input sets changed, bound to the version (or the form) it was staged over; a removal's target, as it
    /// is now. Problems go to <c>problem</c>; nothing is built while any is found.
    /// </summary>
    private sealed partial class Builder(
        LorEvolveDbContext db,
        Guid universeId,
        string userId,
        string key,
        int index,
        AiChangeResource resource,
        AiChangeAction action,
        AiChangeOperationInput input,
        Action<string, string, string?> problem)
    {
        private bool _failed;

        private void Fail(string code, string message, string? field = null)
        {
            _failed = true;
            problem(code, message, field);
        }

        public async Task<AiChangeWork?> BuildAsync(CancellationToken cancellationToken)
        {
            if (action is AiChangeAction.Update or AiChangeAction.Remove
                && resource is not (AiChangeResource.Manuscript or AiChangeResource.Article or AiChangeResource.Chronology)
                && input.TargetId is null)
            {
                Fail(AiChangeCodes.Invalid, "Say which item this changes: its id goes in targetId.", "targetId");
                return null;
            }

            var built = (resource, action) switch
            {
                (_, AiChangeAction.Reorder) => await OrderAsync(cancellationToken),
                (AiChangeResource.Article, _) => await ArticleAsync(cancellationToken),
                (AiChangeResource.PlotArc, _) => await PlotArcAsync(cancellationToken),
                (AiChangeResource.WorldRule, _) => await WorldRuleAsync(cancellationToken),
                (AiChangeResource.ProjectEntry, _) => await ProjectEntryAsync(cancellationToken),
                (AiChangeResource.SystemRule, _) => await SystemRuleAsync(cancellationToken),
                (AiChangeResource.LoreSystem, _) => await LoreSystemAsync(cancellationToken),
                (AiChangeResource.SystemState, _) => await SystemStateAsync(cancellationToken),
                (AiChangeResource.SystemTransition, _) => await SystemTransitionAsync(cancellationToken),
                (AiChangeResource.ProjectType, _) => await ProjectTypeAsync(cancellationToken),
                (AiChangeResource.ProjectField, _) => await ProjectFieldAsync(cancellationToken),
                (AiChangeResource.Idea, _) => await IdeaAsync(cancellationToken),
                (AiChangeResource.LoreType, _) => await LoreTypeAsync(cancellationToken),
                (AiChangeResource.LoreField, _) => await LoreFieldAsync(cancellationToken),
                (AiChangeResource.LoreGroup, _) => await LoreGroupAsync(cancellationToken),
                (AiChangeResource.RelationshipType, _) => await RelationshipKindAsync(cancellationToken),
                (AiChangeResource.Chronology, _) => await ChronologyAsync(cancellationToken),
                (AiChangeResource.ValidationTerm, _) => await TermAsync(cancellationToken),
                (AiChangeResource.Progression, _) => await ProgressionAsync(cancellationToken),
                (AiChangeResource.Media, AiChangeAction.Create) => await MediaAsync(cancellationToken),
                (AiChangeResource.Media, _) => Unsupported(),

                (AiChangeResource.LoreEntry, AiChangeAction.Create) => Work(null, null, Lore(input.Lore, null)),
                (AiChangeResource.LoreEntry, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.LoreAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, Lore(input.Lore, stored.Form))),
                (AiChangeResource.LoreEntry, _) => await StoredAsync(
                    () => AiChangeSnapshots.LoreAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, new RemoveValues(null))),

                (AiChangeResource.Relationship, AiChangeAction.Create) => Work(null, null, Relationship(input.Relationship, null)),
                (AiChangeResource.Relationship, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.RelationshipAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, Relationship(input.Relationship, stored))),
                (AiChangeResource.Relationship, _) => await StoredAsync(
                    () => AiChangeSnapshots.RelationshipAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, new RemoveValues(null))),

                (AiChangeResource.Story, AiChangeAction.Create) => Work(null, null, Story(input.Story, null)),
                (AiChangeResource.Story, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.StoryAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, Story(input.Story, stored.Form))),
                (AiChangeResource.Story, _) => await StoredAsync(
                    () => AiChangeSnapshots.StoryAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, new RemoveValues(input.TargetId))),

                (AiChangeResource.Chapter, AiChangeAction.Create) => Work(null, null, Chapter(input.Chapter, null)),
                (AiChangeResource.Chapter, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.ChapterAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, Chapter(input.Chapter, stored))),
                (AiChangeResource.Chapter, _) => await StoredAsync(
                    () => AiChangeSnapshots.ChapterAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, new RemoveValues(stored.Story.Id))),

                (AiChangeResource.Scene, AiChangeAction.Create) => Work(null, null, Scene(input.Scene, null)),
                (AiChangeResource.Scene, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.SceneAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, Scene(input.Scene, stored.Form))),
                (AiChangeResource.Scene, _) => await StoredAsync(
                    () => AiChangeSnapshots.SceneAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored.Form, stored.Version, new RemoveValues(stored.Form.Story.Id))),

                (AiChangeResource.Manuscript, _) => await ManuscriptAsync(cancellationToken),

                (_, AiChangeAction.Create) => Work(null, null, Moment(input.Timeline, null)),
                (_, AiChangeAction.Update) => await StoredAsync(
                    () => AiChangeSnapshots.MomentAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, Moment(input.Timeline, stored))),
                _ => await StoredAsync(
                    () => AiChangeSnapshots.MomentAsync(db, universeId, input.TargetId!.Value, cancellationToken),
                    stored => Work(stored, null, new RemoveValues(null))),
            };

            if (_failed || built is null)
            {
                return null;
            }

            // An expected version the AI read is held to what is stored now; without one, the change is bound to now.
            if (input.ExpectedVersion is { } expected && built.BaseVersion is { } stored && expected != stored
                && resource is not (AiChangeResource.Manuscript or AiChangeResource.Article))
            {
                Fail(AiChangeCodes.ChangedSince, $"This was saved after you read it (you read version {expected}; it is now {stored}). Read it again, then propose the change.", "expectedVersion");
                return null;
            }

            if (action == AiChangeAction.Update && built.Before is not null && AiChangeSnapshots.Same(built.Before, built.Proposed))
            {
                Fail(AiChangeCodes.Invalid, "This change wouldn't change anything.");
                return null;
            }

            return built;
        }

        private AiChangeWork? Unsupported()
        {
            Fail(AiChangeCodes.Unsupported, "A picture change only adds a picture. Change, reorder or remove pictures by hand in LorEvolve.");
            return null;
        }

        /// <summary>
        /// A picture change carries no file: where it goes, and what the person should upload. The entry must be live - a profile
        /// picture already there is replaced on approval (#445) - and an appearance must be the entry's, with room in its gallery.
        /// Or the entry is one this proposal creates (#466), by its change's id: a profile picture only.
        /// </summary>
        private async Task<AiChangeWork?> MediaAsync(CancellationToken cancellationToken)
        {
            var entryRef = input.Image?.EntryRef?.Trim();
            if (input.Image is not { } image || (image.Entry is null) == string.IsNullOrEmpty(entryRef))
            {
                Fail(AiChangeCodes.Invalid, "Say which entry the picture is for: image.entry for one that exists, or image.entryRef for one this proposal creates.", "image.entry");
                return null;
            }

            if (!string.IsNullOrEmpty(entryRef) && image.Appearance is not null)
            {
                Fail(AiChangeCodes.Unsupported, "A new entry takes only its profile picture in the same proposal. Propose an appearance's picture once the entry exists.", "image.appearance");
                return null;
            }

            if (image.Field is not null && (image.Appearance is not null || !string.IsNullOrEmpty(entryRef)))
            {
                Fail(AiChangeCodes.Unsupported, "An MP3 goes into an Audio field of an entry that exists: give image.entry and image.field, without appearance or entryRef.", "image.field");
                return null;
            }

            var note = image.Note?.Trim();
            if (note is { Length: > AiChangeLimits.SummaryMaxLength })
            {
                Fail(AiChangeCodes.TooLarge, $"Keep the note under {AiChangeLimits.SummaryMaxLength} characters.", "image.note");
                return null;
            }

            // A new entry's id is its create change's operation id, given when the proposal is saved (#466).
            var work = Work(null, null, new MediaValues(
                image.Entry ?? Guid.Empty, image.Appearance, string.IsNullOrEmpty(note) ? null : note, string.IsNullOrEmpty(entryRef) ? null : entryRef, image.Field));
            if (work is not null && image.Entry is { } entityId)
            {
                // Named on the change, so the review links to the entry the picture is for.
                work.TargetId = entityId;
            }

            return work;
        }

        private AiChangeWork? Work(object? before, int? version, object? proposed) =>
            proposed is null || _failed
                ? null
                : new AiChangeWork
                {
                    Key = key,
                    Sequence = index,
                    Resource = resource,
                    Action = action,
                    TargetId = action is AiChangeAction.Create or AiChangeAction.Reorder || resource is AiChangeResource.Manuscript or AiChangeResource.Article
                        ? null
                        : input.TargetId,
                    BaseVersion = version,
                    Before = before,
                    Proposed = proposed,
                    Status = AiChangeOperationStatus.Pending,
                };

        private async Task<AiChangeWork?> StoredAsync<T>(Func<Task<T?>> read, Func<T, AiChangeWork?> build)
            where T : class
        {
            var stored = await read();
            if (stored is null)
            {
                Fail(AiChangeCodes.NotFound, "Nothing with that id is in this universe. It may be in the Trash.", "targetId");
                return null;
            }

            return build(stored);
        }

        private async Task<AiChangeWork?> StoredAsync<T>(Func<Task<T?>> read, Func<T, AiChangeWork?> build)
            where T : struct
        {
            var stored = await read();
            if (stored is null)
            {
                Fail(AiChangeCodes.NotFound, "Nothing with that id is in this universe. It may be in the Trash.", "targetId");
                return null;
            }

            return build(stored.Value);
        }

        // ---------- Each resource's values ----------

        private LoreValues? Lore(AiLoreInput? lore, LoreValues? before)
        {
            if (lore is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the entry's values in lore.", "lore");
                return null;
            }

            if (before is not null && lore.TypeId is { } typeId && typeId != before.TypeId)
            {
                Fail(AiChangeCodes.Unsupported, "An AI change can't move an entry to another type.", "lore.typeId");
            }

            if (before is null && lore.TypeId is null)
            {
                Fail(AiChangeCodes.Invalid, "Choose the entry's lore type: its id goes in lore.typeId.", "lore.typeId");
                return null;
            }

            var fields = (before?.Fields ?? []).ToDictionary(field => field.FieldId);
            var named = new HashSet<Guid>();
            foreach (var field in lore.Fields ?? [])
            {
                if (field?.FieldId is not { } fieldId)
                {
                    Fail(AiChangeCodes.Invalid, "Every field value needs its fieldId.", "lore.fields");
                    continue;
                }

                if (!named.Add(fieldId))
                {
                    Fail(AiChangeCodes.Duplicate, "The same field is listed twice.", $"lore.fields.{fieldId}");
                    continue;
                }

                if (field.Clear == true)
                {
                    fields.Remove(fieldId);
                    continue;
                }

                fields[fieldId] = new LoreFieldValue(
                    fieldId,
                    field.Text,
                    field.Number,
                    field.Boolean,
                    field.Date is { } date ? DateTime.SpecifyKind(date.Date, DateTimeKind.Utc) : null,
                    [.. (field.OptionIds ?? []).Distinct().Order()],
                    Ref(field.Entry, $"lore.fields.{fieldId}"),
                    field.EraId);
            }

            var canon = lore.CanonStatus is null ? before?.CanonStatus ?? CanonStatus.Idea : Canon(lore.CanonStatus, "lore.canonStatus");

            return new LoreValues(
                before?.TypeId ?? lore.TypeId!.Value,
                (lore.Name ?? before?.Name ?? string.Empty).Trim(),
                Cleared(lore.Summary, before?.Summary),
                canon ?? CanonStatus.Idea,
                lore.Aliases is null ? before?.Aliases ?? [] : [.. EntityEndpoints.NormalizedAliases(lore.Aliases).Order(StringComparer.Ordinal)],
                lore.Tags is null ? before?.Tags ?? [] : [.. EntityEndpoints.NormalizedTags(lore.Tags).Values.Order(StringComparer.Ordinal)],
                [.. fields.Values.OrderBy(field => field.FieldId)]);
        }

        private RelationshipValues? Relationship(AiRelationshipInput? relationship, RelationshipValues? before)
        {
            if (relationship is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the relationship's values in relationship.", "relationship");
                return null;
            }

            var typeId = relationship.TypeId ?? before?.TypeId;
            var source = relationship.Source is null ? before?.Source : Ref(relationship.Source, "relationship.source");
            var target = relationship.Target is null ? before?.Target : Ref(relationship.Target, "relationship.target");
            if (typeId is null || source is null || target is null)
            {
                Fail(AiChangeCodes.Invalid, "A relationship needs typeId, source and target.", "relationship");
                return null;
            }

            var canon = relationship.CanonStatus is null ? before?.CanonStatus ?? CanonStatus.Idea : Canon(relationship.CanonStatus, "relationship.canonStatus");
            var start = relationship.ClearStartDate == true ? null : Day(relationship.StartDate) ?? before?.StartDate;
            var end = relationship.ClearEndDate == true ? null : Day(relationship.EndDate) ?? before?.EndDate;
            return new RelationshipValues(typeId.Value, source, target, canon ?? CanonStatus.Idea, start, end, Cleared(relationship.Notes, before?.Notes));
        }

        private StoryValues? Story(AiStoryInput? story, StoryValues? before)
        {
            if (story is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the story's values in story.", "story");
                return null;
            }

            StoryStatus? status = story.Status?.Trim().ToLowerInvariant() switch
            {
                null => before?.Status ?? StoryStatus.Planning,
                "planning" => StoryStatus.Planning,
                "drafting" => StoryStatus.Drafting,
                "complete" or "completed" => StoryStatus.Complete,
                _ => null,
            };

            if (status is null)
            {
                Fail(AiChangeCodes.Invalid, "A story's status is planning, drafting or complete.", "story.status");
                return null;
            }

            return new StoryValues((story.Title ?? before?.Title ?? string.Empty).Trim(), Cleared(story.Premise, before?.Premise), status.Value);
        }

        private ChapterValues? Chapter(AiChapterInput? chapter, ChapterValues? before)
        {
            if (chapter is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the chapter's values in chapter.", "chapter");
                return null;
            }

            var story = before?.Story ?? Ref(chapter.Story, "chapter.story");
            if (story is null)
            {
                Fail(AiChangeCodes.Invalid, "Say which story the chapter is in.", "chapter.story");
                return null;
            }

            if (chapter.NoArc == true && (chapter.Arc is not null || before is null))
            {
                Fail(AiChangeCodes.Invalid, "noArc takes an existing chapter out of its arc: leave out arc with it, and leave both out on create for no arc.", "chapter.noArc");
                return null;
            }

            var arc = chapter.NoArc == true ? null : chapter.Arc is null ? before?.Arc : Ref(chapter.Arc, "chapter.arc");
            return new ChapterValues(story, (chapter.Title ?? before?.Title ?? string.Empty).Trim(), Cleared(chapter.Summary, before?.Summary), Cleared(chapter.Notes, before?.Notes), arc);
        }

        private SceneValues? Scene(AiSceneInput? scene, SceneValues? before)
        {
            if (scene is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the scene's values in scene.", "scene");
                return null;
            }

            var story = before?.Story ?? Ref(scene.Story, "scene.story");
            if (story is null)
            {
                Fail(AiChangeCodes.Invalid, "Say which story the scene is in.", "scene.story");
                return null;
            }

            var lore = scene.Lore is null
                ? before?.Lore ?? []
                : scene.Lore.Select(reference => Ref(reference, "scene.lore")).OfType<AiRef>().Distinct().ToList();

            return new SceneValues(
                story,
                scene.Chapter is null ? before?.Chapter : Ref(scene.Chapter, "scene.chapter"),
                (scene.Title ?? before?.Title ?? string.Empty).Trim(),
                Cleared(scene.Summary, before?.Summary),
                Cleared(scene.Notes, before?.Notes),
                scene.PointOfView is null ? before?.PointOfView : Ref(scene.PointOfView, "scene.pointOfView"),
                scene.Date is null ? before?.Date : new ChronologyValue(scene.Date.EraId, scene.Date.Year, scene.Date.Month, scene.Date.Day, scene.Date.MonthId),
                [.. lore.OrderBy(reference => reference.Id).ThenBy(reference => reference.Key, StringComparer.Ordinal)],
                scene.Beats is null
                    ? before?.Beats
                    : [.. scene.Beats.Select(beat => new BeatValues((beat?.Title ?? string.Empty).Trim(), string.IsNullOrWhiteSpace(beat?.Note) ? null : beat.Note.Trim()))]);
        }

        private async Task<AiChangeWork?> ManuscriptAsync(CancellationToken cancellationToken)
        {
            var manuscript = input.Manuscript;
            if (manuscript is null || Ref(manuscript.Scene, "manuscript.scene") is not { } scene)
            {
                Fail(AiChangeCodes.Invalid, "Put the prose in manuscript, with the scene it belongs to.", "manuscript");
                return null;
            }

            bool? append = manuscript.Mode?.Trim().ToLowerInvariant() switch
            {
                "append" => true,
                "replace" => false,
                _ => null,
            };

            if (append is null || manuscript.Text is null)
            {
                Fail(AiChangeCodes.Invalid, "Say whether the text is appended or replaces the prose (mode), and send the text.", "manuscript.mode");
                return null;
            }

            if (append.Value && manuscript.Text.Trim().Length == 0)
            {
                Fail(AiChangeCodes.Invalid, "There's no text to add.", "manuscript.text");
                return null;
            }

            // A scene this proposal creates starts with no prose: version 0, nothing to overwrite.
            if (scene.Id is not { } sceneId)
            {
                return Work(null, 0, new ManuscriptValues(scene, null, append.Value, manuscript.Text));
            }

            var storyId = await db.Scenes.AsNoTracking()
                .Where(row => row.Id == sceneId && row.DeletedAt == null && row.Story!.UniverseId == universeId && row.Story.DeletedAt == null)
                .Select(row => (Guid?)row.StoryId)
                .FirstOrDefaultAsync(cancellationToken);
            if (storyId is null)
            {
                Fail(AiChangeCodes.NotFound, "That scene isn't in this universe, or it is in the Trash.", "manuscript.scene");
                return null;
            }

            var (current, version) = (await AiChangeSnapshots.ManuscriptAsync(db, sceneId, cancellationToken))!.Value;

            // Replacing prose must name the version it was written over, so newer prose is never overwritten unseen.
            if (!append.Value && input.ExpectedVersion is null)
            {
                Fail(AiChangeCodes.Invalid, "To replace a manuscript, read it first and send its manuscriptVersion as expectedVersion.", "expectedVersion");
                return null;
            }

            if (input.ExpectedVersion is { } expected && expected != version)
            {
                Fail(AiChangeCodes.ChangedSince, $"This manuscript was saved after you read it (you read version {expected}; it is now {version}). Read it again first.", "expectedVersion");
                return null;
            }

            if (!append.Value && string.Equals(current, manuscript.Text, StringComparison.Ordinal))
            {
                Fail(AiChangeCodes.Invalid, "This change wouldn't change anything.");
                return null;
            }

            var work = Work(null, version, new ManuscriptValues(scene, storyId, append.Value, manuscript.Text));
            if (work is not null)
            {
                work.TargetId = sceneId;
            }

            return work;
        }

        private TimelineValues? Moment(AiTimelineInput? moment, TimelineValues? before)
        {
            if (moment is null)
            {
                Fail(AiChangeCodes.Invalid, "Put the moment's values in timeline.", "timeline");
                return null;
            }

            var canon = moment.CanonStatus is null ? before?.CanonStatus ?? CanonStatus.Idea : Canon(moment.CanonStatus, "timeline.canonStatus");
            var participants = moment.Participants is null
                ? before?.Participants ?? []
                : moment.Participants.Select(reference => Ref(reference, "timeline.participants")).OfType<AiRef>().Distinct().ToList();
            var title = (moment.Title ?? before?.Title ?? string.Empty).Trim();
            var description = Cleared(moment.Description, before?.Description);
            var ordered = Sorted(participants);
            var stories = moment.Stories is null
                ? before?.Stories ?? []
                : Sorted(moment.Stories.Select(reference => Ref(reference, "timeline.stories")).OfType<AiRef>().Distinct());
            var details = moment.ClearDetails == true
                ? null
                : moment.Details is { } asked
                    ? new MomentDetailsValues(asked.EventKindId, asked.MethodId, Ref(asked.Participant, "timeline.details.participant"))
                    : before?.Details;
            if (details is { EventKindId: null, MethodId: null, Participant: null })
            {
                details = null;
            }

            if (moment.Date is not { } date)
            {
                return before is null
                    ? new TimelineValues(title, description, canon ?? CanonStatus.Idea, TimelineDateKind.Unknown, null, null, null, null, null, null, null, null, null, null, null, ordered, stories, details)
                    : before with { Title = title, Description = description, CanonStatus = canon ?? before.CanonStatus, Participants = ordered, Stories = stories, Details = details };
            }

            TimelineDateKind? kind = date.Kind?.Trim().ToLowerInvariant() switch
            {
                "exact" => TimelineDateKind.Exact,
                "approximate" => TimelineDateKind.Approximate,
                "range" => TimelineDateKind.Range,
                "unknown" or null => TimelineDateKind.Unknown,
                _ => null,
            };

            if (kind is null)
            {
                Fail(AiChangeCodes.Invalid, "A moment's date kind is exact, approximate, range or unknown.", "timeline.date.kind");
                return null;
            }

            return new TimelineValues(
                title,
                description,
                canon ?? CanonStatus.Idea,
                kind.Value,
                date.StartYear,
                date.StartMonth,
                date.StartDay,
                date.EndYear,
                date.EndMonth,
                date.EndDay,
                string.IsNullOrWhiteSpace(date.EraLabel) ? null : date.EraLabel.Trim(),
                date.StartEraId,
                date.EndEraId,
                date.StartMonthId,
                date.EndMonthId,
                ordered,
                stories,
                details);
        }

        // ---------- Shared pieces ----------

        /// <summary>A reference the AI gave: exactly one of an id and another change's id.</summary>
        private AiRef? Ref(AiRefInput? reference, string field)
        {
            if (reference is null)
            {
                return null;
            }

            var other = reference.Ref?.Trim();
            if ((reference.Id is null) == string.IsNullOrEmpty(other))
            {
                Fail(AiChangeCodes.Invalid, "A reference needs exactly one of id (something that exists) and ref (another change's id).", field);
                return null;
            }

            return reference.Id is { } id ? AiRef.To(id) : new AiRef(null, other);
        }

        private CanonStatus? Canon(string text, string field)
        {
            CanonStatus? status = text.Trim().ToLowerInvariant() switch
            {
                "idea" => CanonStatus.Idea,
                "draft" => CanonStatus.Draft,
                "canon" => CanonStatus.Canon,
                _ => null,
            };

            if (status is null)
            {
                Fail(AiChangeCodes.Invalid, "A canon status is idea, draft or canon.", field);
            }

            return status;
        }

        /// <summary>An optional text on an update: left out keeps it, an empty one clears it.</summary>
        private static string? Cleared(string? text, string? before) =>
            text is null ? before : string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        /// <summary>A set of references in the fixed order a stored form holds them, so two equal sets compare equal.</summary>
        private static List<AiRef> Sorted(IEnumerable<AiRef> references) =>
            [.. references.OrderBy(reference => reference.Id).ThenBy(reference => reference.Key, StringComparer.Ordinal)];

        /// <summary>A calendar date, as a relationship stores it: the day, in UTC.</summary>
        private static DateTime? Day(DateTime? date) => date is { } value ? DateTime.SpecifyKind(value.Date, DateTimeKind.Utc) : null;
    }
}

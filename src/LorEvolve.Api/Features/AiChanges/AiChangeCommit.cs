using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Ideas;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Relationships;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Progression;
using LorEvolve.Api.Features.Storage;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Systems;
using LorEvolve.Api.Features.Timeline;
using LorEvolve.Api.Features.Universes;
using LorEvolve.Api.Features.WorldRules;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.AiChanges;

/// <summary>
/// Decisions on a proposal (ADR 0047): approve a set of its pending changes, reject some or all, or edit one before
/// approving. Only a signed-in person decides - never a token, never the AI.
///
/// <para><b>An approval is one transaction.</b> The selected changes are applied together, in dependency order, each through
/// its resource's own write path as the approver, under one run of the Canon promotion gate; the proposal's own record of
/// what was applied is written in the same transaction. Any refusal - a check, a write path, the gate - rolls all of it
/// back and leaves every selected change pending. Nothing is ever marked applied before its write succeeded.</para>
///
/// <para><b>Checked again inside it.</b> The approver's role and the proposer's, the app's permission to propose, the
/// revision the approver reviewed, that each change is still pending, that everything a change needs is selected or
/// already applied, and every check staging made - edit versions and stored forms included - all read inside the
/// transaction the writes commit in, which SQLite's single writer serialises. Two approvers racing: the second finds the
/// changes decided.</para>
///
/// <para><b>Idempotent.</b> An approval names its own id. Sent again - a lost answer, a double click - it finds the changes
/// it already applied under that id and answers with the same receipt, applying nothing twice.</para>
/// </summary>
internal static class AiChangeCommit
{
    public static async Task<IResult> ApproveAsync(
        LorEvolveDbContext db,
        CanonPromotionGate gate,
        AiChangeProgress progress,
        TimeProvider clock,
        Guid universeId,
        Guid proposalId,
        string approverId,
        AiChangeApproveRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ApprovalId is not { } approvalId || request.OperationIds is not { Count: > 0 } selected || request.Revision is not { } revision)
        {
            return Problems.Field(
                "operationIds",
                "Choose the changes to approve, with the proposal's revision and an approval id.");
        }

        if (selected.Distinct().Count() != selected.Count)
        {
            return Problems.Field("operationIds", "Each change is listed once.");
        }

        await AiChangeRetention.SweepAsync(db, clock.GetUtcNow().UtcDateTime, cancellationToken);

        // A repeated approval answers from what the first one applied, without a rule sweep.
        if (await ReplayAsync(db, universeId, proposalId, approvalId, selected, approverId, cancellationToken) is { } replayed)
        {
            return replayed;
        }

        // A picture counts against the universe owner's storage once it is attached (ADR 0042), so its room is held now,
        // before the approval's transaction, as every upload holds it before its commit; the commit consumes it, and every
        // hold is given back afterwards - one already consumed is gone, so giving it back does nothing.
        var holds = new Dictionary<Guid, StorageHold?>();
        progress.Report(approvalId, approverId, 0, selected.Count);
        try
        {
            var staged = await db.AiChangeMedia.AsNoTracking()
                .Where(media => media.UniverseId == universeId && selected.Contains(media.OperationId))
                .Select(media => new { media.OperationId, media.ByteSize })
                .ToListAsync(cancellationToken);
            if (staged.Count > 0)
            {
                var ownerId = await db.Universes.Where(universe => universe.Id == universeId).Select(universe => universe.OwnerId).SingleAsync(cancellationToken);
                foreach (var media in staged)
                {
                    if (await AccountStorage.ReserveAsync(db, clock, ownerId, media.ByteSize, cancellationToken) is not { } hold)
                    {
                        return StorageQuota.Exceeded(isOwner: ownerId == approverId);
                    }

                    holds[media.OperationId] = hold;
                }
            }

            return await gate.RunAsync(
                universeId,
                token => ApplyAsync(db, clock, progress, universeId, proposalId, approverId, approvalId, revision, selected, holds, token),
                cancellationToken);
        }
        finally
        {
            progress.Finish(approvalId);
            foreach (var hold in holds.Values)
            {
                await AccountStorage.ReleaseAsync(db, hold, NullLogger.Instance);
            }
        }
    }

    private static async Task<IResult?> ReplayAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid proposalId,
        Guid approvalId,
        IReadOnlyList<Guid> selected,
        string approverId,
        CancellationToken cancellationToken)
    {
        var applied = await db.AiChangeOperations.AsNoTracking()
            .Where(operation => operation.ProposalId == proposalId
                && operation.Proposal!.UniverseId == universeId
                && operation.ApprovalId == approvalId)
            .OrderBy(operation => operation.ResolvedAt)
            .ThenBy(operation => operation.Sequence)
            .ToListAsync(cancellationToken);

        if (applied.Count == 0)
        {
            return null;
        }

        if (Mismatch(applied, selected, approverId) is { } refused)
        {
            return refused;
        }

        var role = await UniverseAccess.RoleAsync(db, universeId, approverId, cancellationToken);
        var proposal = role is { } effective ? await AiChangeViews.ReadAsync(db, universeId, proposalId, approverId, effective, cancellationToken) : null;
        return proposal is null ? Results.NotFound() : Results.Ok(new AiChangeReceipt(approvalId, Receipt(applied), proposal));
    }

    /// <summary>
    /// Whether a request naming an approval id already used is that same approval sent again, or a refusal. A retry must name
    /// exactly the changes that approval applied - no fewer, no more - and come from the person who approved them; anything
    /// else is a different request reusing the id, refused with 409 <see cref="AiChangeCodes.ApprovalMismatch"/> so it can
    /// neither apply anything nor be answered with someone else's receipt.
    /// </summary>
    private static IResult? Mismatch(List<AiChangeOperation> applied, IReadOnlyList<Guid> selected, string approverId) =>
        applied.Select(operation => operation.Id).ToHashSet().SetEquals(selected)
            && applied.All(operation => operation.ResolvedByUserId == approverId)
            ? null
            : Refused(
                AiChangeCodes.ApprovalMismatch,
                "Approval id already used",
                "That approval id was already used for a different approval. Nothing was applied. Approve again with a new id.");

    /// <summary>Inside the gate's transaction: everything checked again, then every selected change applied, or none.</summary>
    private static async Task<IResult> ApplyAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        AiChangeProgress progress,
        Guid universeId,
        Guid proposalId,
        string approverId,
        Guid approvalId,
        int revision,
        IReadOnlyList<Guid> selected,
        IReadOnlyDictionary<Guid, StorageHold?> holds,
        CancellationToken cancellationToken)
    {
        var proposal = await db.AiChangeProposals
            .Include(row => row.Operations)
            .FirstOrDefaultAsync(row => row.Id == proposalId && row.UniverseId == universeId, cancellationToken);
        if (proposal is null || !AiChangeViews.MayRead(proposal, approverId))
        {
            return Results.NotFound();
        }

        // The approver's role, now: approving is applying, so it takes the role that could make the change by hand.
        if (await UniverseAccess.RoleAsync(db, universeId, approverId, cancellationToken) is not { } approver)
        {
            return Results.NotFound();
        }

        // Read again in here: a second request with this id that waited behind the first finds its receipt - only when it
        // is the very same request, by the same person.
        var mine = proposal.Operations.Where(operation => operation.ApprovalId == approvalId).ToList();
        if (mine.Count > 0)
        {
            if (Mismatch(mine, selected, approverId) is { } refused)
            {
                return refused;
            }

            return Results.Ok(new AiChangeReceipt(approvalId, Receipt(mine), (await AiChangeViews.ReadAsync(db, universeId, proposalId, approverId, approver, cancellationToken))!));
        }

        if (proposal.Status != AiChangeProposalStatus.Open)
        {
            return Refused(AiChangeCodes.NotOpen, "This proposal is closed", "Nothing in it can be approved any more.");
        }

        if (proposal.Revision != revision)
        {
            return Refused(AiChangeCodes.ProposalChanged, "Proposal changed", "Someone edited these changes after you opened them. Nothing was applied. Review them again.");
        }

        var byId = proposal.Operations.ToDictionary(operation => operation.Id);
        if (selected.Any(id => !byId.ContainsKey(id)))
        {
            return Problems.Field("operationIds", "Choose changes from this proposal.");
        }

        var chosen = selected.Select(id => byId[id]).ToList();
        if (chosen.Any(operation => operation.Status != AiChangeOperationStatus.Pending))
        {
            return Refused(AiChangeCodes.AlreadyDecided, "Already decided", "Someone already approved or rejected some of these changes. Nothing was applied.");
        }

        if (chosen.Any(operation => !AiChangePermissions.MayApprove(approver, operation.Resource, operation.Action)))
        {
            return UniverseAccess.PermissionDenied();
        }

        // The person it was staged for, and the app it came through, must still be able to propose it.
        if (await AiChangeViews.BlockedAsync(db, proposal, cancellationToken) is { } blocked)
        {
            return Refused(AiChangeCodes.Blocked, "Can't be approved", blocked);
        }

        var proposerRole = (await UniverseAccess.RoleAsync(db, universeId, proposal.ProposedByUserId, cancellationToken))!.Value;
        if (chosen.Any(operation => !AiChangePermissions.MayStage(proposerRole, operation.Resource, operation.Action)))
        {
            return Refused(AiChangeCodes.Blocked, "Can't be approved", "The person who asked for these changes can no longer propose some of them. Reject them instead.");
        }

        var works = proposal.Operations.OrderBy(operation => operation.Sequence).Select(AiChangeWork.From).ToList();
        await new AiChangeChecker(db, universeId, proposal.ProposedByUserId).CheckAsync(works, cancellationToken);
        var worksById = works.ToDictionary(work => work.OperationId);
        var byKey = works.ToDictionary(work => work.Key, StringComparer.Ordinal);
        var picked = chosen.Select(operation => worksById[operation.Id]).ToList();
        var pickedKeys = picked.Select(work => work.Key).ToHashSet(StringComparer.Ordinal);

        // Everything a selected change needs must come with it, or have been applied already.
        var missing = picked
            .SelectMany(work => work.DependsOn)
            .Where(key => !pickedKeys.Contains(key) && byKey[key].Status != AiChangeOperationStatus.Committed)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (missing.Count > 0)
        {
            return Refused(
                AiChangeCodes.MissingDependency,
                "Approve these together",
                "Some of these changes need others you didn't select. Select them too, or reject the changes that need them.",
                new Dictionary<string, object?> { ["needs"] = missing });
        }

        var troubled = picked.Where(work => work.Issues.Count > 0).ToList();
        if (troubled.Count > 0)
        {
            return Refused(
                AiChangeCodes.CannotApprove,
                "Can't be approved yet",
                "Some of these changes can't be applied as they stand. Nothing was applied.",
                new Dictionary<string, object?>
                {
                    ["operations"] = troubled.Select(work => new { operationId = work.OperationId, key = work.Key, issues = work.Issues }).ToList(),
                });
        }

        var made = works.Where(work => work.Status == AiChangeOperationStatus.Committed && work.ResultId is not null)
            .ToDictionary(work => work.Key, work => work.ResultId!.Value, StringComparer.Ordinal);
        var now = clock.GetUtcNow().UtcDateTime;

        var applied = 0;
        foreach (var work in Ordered(picked, pickedKeys))
        {
            var (resultId, problem) = await RunAsync(db, clock, universeId, approverId, work, made, holds, cancellationToken);
            if (problem is not null)
            {
                return CommitRefused(work, problem);
            }

            if (work.Action == AiChangeAction.Create)
            {
                made[work.Key] = resultId!.Value;
            }

            var row = byId[work.OperationId];
            row.Status = AiChangeOperationStatus.Committed;
            row.ResultId = resultId ?? work.TargetId;
            row.ApprovalId = approvalId;
            row.ResolvedByUserId = approverId;
            row.ResolvedAt = now;
            progress.Report(approvalId, approverId, ++applied, picked.Count);
        }

        Close(proposal, now);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new AiChangeReceipt(
            approvalId,
            Receipt([.. Ordered(picked, pickedKeys).Select(work => byId[work.OperationId])]),
            (await AiChangeViews.ReadAsync(db, universeId, proposalId, approverId, approver, cancellationToken))!));
    }

    /// <summary>
    /// A new entry is created with its change's operation id (#466): a picture staged for it in the same proposal is held under
    /// that id, and attached right after it in the same approval.
    /// </summary>
    private static Guid? NewEntryId(AiChangeWork work) => work.OperationId == Guid.Empty ? null : work.OperationId;

    /// <summary>The selected changes in an order that puts every one after what it needs; otherwise as the AI listed them.</summary>
    private static List<AiChangeWork> Ordered(List<AiChangeWork> picked, HashSet<string> keys)
    {
        var ordered = new List<AiChangeWork>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var left = picked.OrderBy(work => work.Sequence).ToList();
        while (left.Count > 0)
        {
            var next = left.First(work => work.DependsOn.All(key => !keys.Contains(key) || done.Contains(key)));
            ordered.Add(next);
            done.Add(next.Key);
            left.Remove(next);
        }

        return ordered;
    }

    /// <summary>
    /// One change through its resource's own write path, as the approver, with every reference resolved to a real id. The
    /// id it made or changed, or the write path's own refusal.
    /// </summary>
    private static async Task<(Guid? Id, IResult? Problem)> RunAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        Guid universeId,
        string approverId,
        AiChangeWork work,
        Dictionary<string, Guid> made,
        IReadOnlyDictionary<Guid, StorageHold?> holds,
        CancellationToken cancellationToken)
    {
        Guid Id(AiRef reference) => reference.Id ?? made[reference.Key!];
        Task<Projects.CreativeProject?> ProjectAsync(Guid projectId) =>
            db.CreativeProjects.FirstOrDefaultAsync(project => project.Id == projectId && project.UniverseId == universeId, cancellationToken);
        var target = work.TargetId;

        switch (work.Proposed)
        {
            case RemoveValues remove:
                // To the Trash - or an idea to its owner's deleted ideas - through each resource's own lifecycle; never a
                // permanent delete (ADR 0048).
                var trashed = work.Resource switch
                {
                    AiChangeResource.LoreEntry => await EntityEndpoints.TrashCoreAsync(universeId, target!.Value, db, cancellationToken),
                    AiChangeResource.Story => await StoryEndpoints.TrashCoreAsync(db, universeId, target!.Value, cancellationToken),
                    AiChangeResource.Chapter => await ChapterEndpoints.TrashCoreAsync(db, universeId, remove.StoryId!.Value, target!.Value, cancellationToken),
                    AiChangeResource.Scene => await SceneEndpoints.TrashCoreAsync(db, universeId, remove.StoryId!.Value, target!.Value, cancellationToken),
                    AiChangeResource.Relationship => await RelationshipEndpoints.TrashCoreAsync(universeId, target!.Value, db, cancellationToken),
                    AiChangeResource.TimelineEvent => await TimelineEndpoints.TrashCoreAsync(universeId, target!.Value, db, cancellationToken),
                    AiChangeResource.PlotArc => await PlotArcEndpoints.TrashCoreAsync(db, universeId, remove.StoryId!.Value, target!.Value, cancellationToken),
                    AiChangeResource.WorldRule => await WorldRuleEndpoints.TrashCoreAsync(db, null, universeId, target!.Value, cancellationToken),
                    AiChangeResource.ProjectEntry => await ProjectEntityEndpoints.TrashCoreAsync(
                        db,
                        await db.Entities.IgnoreQueryFilters()
                            .Where(entry => entry.Id == target!.Value)
                            .Select(entry => entry.ProjectId!.Value)
                            .SingleAsync(cancellationToken),
                        target!.Value,
                        cancellationToken),
                    AiChangeResource.Idea => await IdeaEndpoints.DeleteCoreAsync(db, approverId, target!.Value, cancellationToken),

                    // A field is archived, never deleted: it keeps every value and comes back with a restore (Issue #39).
                    AiChangeResource.LoreField => await EntityTypeEndpoints.ArchiveFieldCoreAsync(
                        db, universeId, ((FieldValues)work.Before!).Type.Id!.Value, target!.Value, cancellationToken),
                    _ => throw new InvalidOperationException($"A {work.Resource} change is never a removal."),
                };
                return Done(trashed, target);

            case OrderValues order:
                return Done(await ReorderAsync(db, universeId, work.Resource, order, Id, cancellationToken), order.Story.Id);

            case ArticleValues article:
                var entityId = Id(article.Entry);
                var (written, _) = (await AiChangeSnapshots.ArticleAsync(db, universeId, entityId, cancellationToken)) ?? (string.Empty, 0);
                return Done(
                    await EntityArticleEndpoints.SaveCoreAsync(
                        db,
                        universeId,
                        entityId,
                        new EntityArticleRequest(AiChangeArticles.Document(written, article.Append, article.Blocks), work.BaseVersion),
                        approverId,
                        cancellationToken),
                    entityId);

            case PlotArcValues arc:
                var plotArc = new PlotArcRequest(arc.Title, arc.Description, arc.Notes);
                return work.Action == AiChangeAction.Create
                    ? Made<PlotArcResponse>(await PlotArcEndpoints.CreateCoreAsync(db, universeId, Id(arc.Story), plotArc, cancellationToken), detail => detail.Id)
                    : Done(await PlotArcEndpoints.UpdateCoreAsync(db, universeId, Id(arc.Story), target!.Value, plotArc, cancellationToken), target);

            case ProjectEntryValues proposed:
                // One path with the route's (#148): the same create, the same field preparation, the same history.
                // A type or a field this proposal created is named by its change's key, and stands for what that made.
                var entryType = proposed.TypeRef is { } typeKey ? Id(new AiRef(null, typeKey)) : proposed.TypeId;
                var projectValues = await ProjectEntityEndpoints.ValuesFromChoicesAsync(
                    db,
                    [.. proposed.Fields.Select(field => (
                        field.FieldRef is { } fieldKey ? Id(new AiRef(null, fieldKey)) : field.FieldId,
                        field.Text,
                        field.Number,
                        field.Boolean,
                        field.Date,
                        (IReadOnlyList<string>?)field.Choices,
                        field.LinkedEntryId))],
                    cancellationToken);

                if (work.Action == AiChangeAction.Create)
                {
                    var created = await ProjectEntityEndpoints.CreateCoreAsync(
                        db,
                        universeId,
                        proposed.ProjectId,
                        entryType,
                        proposed.Name,
                        proposed.Summary,
                        proposed.CanonEntryId,
                        projectValues,
                        approverId,
                        cancellationToken,
                        NewEntryId(work));

                    return created.Problem is not null
                        ? Done(created.Problem, null)
                        : Done(Results.NoContent(), created.Id);
                }

                return Done(
                    await ProjectEntityEndpoints.UpdateCoreAsync(
                        db,
                        universeId,
                        proposed.ProjectId,
                        target!.Value,
                        entryType,
                        proposed.Name,
                        proposed.Summary,
                        proposed.CanonEntryId,
                        projectValues,
                        approverId,
                        cancellationToken),
                    target);

            case SystemRuleValues systemRule:
            {
                // The route's own create and update (ADR 0072). An update names the version staging read, so a rule an
                // author saved since is refused as changed rather than overwritten by the AI's older text.
                var ruleRequest = AiChangeChecker.RuleRequest(
                    systemRule,
                    [.. systemRule.DependsOn.Select(Id)],
                    work.Action == AiChangeAction.Create ? null : work.BaseVersion);
                return work.Action == AiChangeAction.Create
                    ? Made<SystemRuleDetail>(await SystemRuleEndpoints.CreateCoreAsync(db, universeId, ruleRequest, cancellationToken), detail => detail.Id)
                    : Done(await SystemRuleEndpoints.UpdateCoreAsync(db, universeId, target!.Value, ruleRequest, cancellationToken), target);
            }

            case LoreSystemValues loreSystem:
            {
                // The System's own write first, then its rule list as the difference from the stored one, through the
                // System's link and unlink paths: a rule left out is unlinked, never deleted.
                var saved = work.Action == AiChangeAction.Create
                    ? Made<SystemDetail>(
                        await SystemEndpoints.CreateCoreAsync(db, universeId, new SystemRequest(loreSystem.Name, loreSystem.Summary, loreSystem.ProjectId), cancellationToken),
                        detail => detail.Id)
                    : Done(
                        await SystemEndpoints.UpdateCoreAsync(
                            db,
                            universeId,
                            target!.Value,
                            new SystemRequest(loreSystem.Name, loreSystem.Summary, loreSystem.ProjectId, work.BaseVersion),
                            cancellationToken),
                        target);

                if (saved.Problem is not null)
                {
                    return saved;
                }

                return await RelinkAsync(db, universeId, saved.Id!.Value, [.. loreSystem.RuleIds.Select(Id)], cancellationToken) is { } refused
                    ? (null, refused)
                    : saved;
            }

            case SystemStateValues or SystemTransitionValues:
            {
                // The machine's own save (#361): the machine as it is now with this one change in it, saved whole through
                // the route's checks. Staleness was checked before anything here was written, and an earlier change of
                // this approval may have saved the machine since, so it is saved under the System's current version.
                var systemId = Id(work.Proposed is SystemStateValues state ? state.System : ((SystemTransitionValues)work.Proposed).System);
                var system = await db.LoreSystems.AsNoTracking()
                    .FirstOrDefaultAsync(candidate => candidate.Id == systemId && candidate.UniverseId == universeId, cancellationToken);
                if (system is null)
                {
                    return Done(Results.NotFound(), null);
                }

                var itemId = work.Action == AiChangeAction.Create ? Guid.NewGuid() : target!.Value;
                var (document, problem) = AiChangeChecker.Machine(
                    AiChangeChecker.MachineDocument(await SystemMachineEndpoints.DetailAsync(db, system, cancellationToken)),
                    work.Action,
                    itemId,
                    work.Proposed,
                    Id);
                if (problem is { } refused)
                {
                    return Done(Problems.Field(refused.Field, refused.Message), null);
                }

                var saved = Done(
                    await SystemMachineEndpoints.SaveCoreAsync(db, universeId, systemId, document! with { ExpectedVersion = system.Version }, cancellationToken),
                    itemId);

                // The save deletes the stored rows past the change tracker and writes them back under the same ids; let go
                // of what it tracked, so a later change of this approval can save the same machine again.
                foreach (var tracked in db.ChangeTracker.Entries()
                             .Where(row => row.Entity is SystemMachine or SystemState or SystemTransition)
                             .ToList())
                {
                    tracked.State = EntityState.Detached;
                }

                return saved;
            }

            // A project's own schema, through the project Types screen's write paths, never the lore's.
            case ProjectTypeValues projectType:
            {
                if (await ProjectAsync(projectType.ProjectId) is not { } project)
                {
                    return Done(Results.NotFound(), null);
                }

                var request = new ProjectEntityTypeRequest(
                    projectType.Name,
                    projectType.Description,
                    projectType.Icon,
                    projectType.AccentColor,
                    projectType.Parent is { } typeParent ? Id(typeParent) : null);
                return work.Action == AiChangeAction.Create
                    ? Made<ProjectEntityTypeResponse>(await ProjectEntityTypeEndpoints.CreateTypeCoreAsync(db, project, request, cancellationToken), detail => detail.Id)
                    : Done(await ProjectEntityTypeEndpoints.UpdateTypeCoreAsync(db, project, target!.Value, request, cancellationToken), target);
            }

            case ProjectSchemaFieldValues projectField:
            {
                if (await ProjectAsync(projectField.ProjectId) is not { } project)
                {
                    return Done(Results.NotFound(), null);
                }

                var fieldType = Id(projectField.Type);
                var request = new ProjectEntityFieldRequest(projectField.Name, projectField.Kind, projectField.IsRequired, projectField.Options);
                return work.Action == AiChangeAction.Create
                    ? Made<ProjectEntityTypeResponse>(
                        await ProjectEntityTypeEndpoints.AddFieldCoreAsync(db, project, fieldType, request, cancellationToken),
                        detail => detail.Fields.Single(added => added.Name == projectField.Name).Id)
                    : Done(await ProjectEntityTypeEndpoints.UpdateFieldCoreAsync(db, project, fieldType, target!.Value, request, cancellationToken), target);
            }

            case WorldRuleValues rule:
                var stated = new WorldRuleRequest(
                    rule.Title,
                    rule.Description,
                    work.Action == AiChangeAction.Create
                        ? null
                        : await db.WorldRules.Where(row => row.Id == target).Select(row => (DateTime?)row.UpdatedAt).SingleAsync(cancellationToken),
                    rule.Check is { } check
                        ? new WorldRuleValidationRequest(WorldRuleValidationKind.MaxOccurrencesPerParticipantAndMethod, check.EventKindId, check.MethodId, check.MaxOccurrences)
                        : new WorldRuleValidationRequest(WorldRuleValidationKind.None, null, null, null));
                return work.Action == AiChangeAction.Create
                    ? Made<WorldRuleDetail>(await WorldRuleEndpoints.CreateCoreAsync(db, null, universeId, stated, cancellationToken), detail => detail.Id)
                    : Done(await WorldRuleEndpoints.UpdateCoreAsync(db, null, universeId, target!.Value, stated, cancellationToken), target);

            case IdeaValues idea:
                // Always the approver's own idea, in this universe: the approval already required the approver to be the
                // owner who asked for it (ADR 0048).
                var kept = new IdeaRequest(
                    idea.Title,
                    idea.Body,
                    universeId,
                    [.. idea.References.Select(reference => new IdeaReferenceInput(reference.Kind, Id(reference.Target)))],
                    work.Action == AiChangeAction.Create
                        ? null
                        : await db.Ideas.Where(row => row.Id == target).Select(row => (DateTime?)row.UpdatedAt).SingleAsync(cancellationToken),
                    idea.ProjectId);
                return work.Action == AiChangeAction.Create
                    ? Made<IdeaDetail>(await IdeaEndpoints.CreateCoreAsync(db, approverId, kept, cancellationToken), detail => detail.Id)
                    : Done(await IdeaEndpoints.UpdateCoreAsync(db, approverId, target!.Value, kept, cancellationToken), target);

            // Schema (ADR 0062): each definition through the Types screen's own write path, as the approver.
            case TypeValues type:
                var typed = new EntityTypeRequest(
                    type.Name,
                    type.Description,
                    type.Icon,
                    type.AccentColor,
                    null,
                    type.FamilyTreeEligible,
                    new EntityTypeParentChoice(type.Parent is { } parent ? Id(parent) : null),
                    [.. type.Groups.Select(group => new EntityTypeGroupChoice(Id(group)))]);
                return work.Action == AiChangeAction.Create
                    ? Made<EntityTypeResponse>(await EntityTypeEndpoints.CreateCoreAsync(db, universeId, typed, cancellationToken), detail => detail.Id)
                    : Done(await EntityTypeEndpoints.UpdateCoreAsync(db, universeId, target!.Value, typed, cancellationToken), target);

            case FieldValues field:
                var ofType = Id(field.Type);
                var defined = new FieldDefinitionRequest(
                    field.Name,
                    field.Kind,
                    field.Required,
                    null,
                    field.DefaultValue,
                    field.Options,
                    field.Semantic,
                    field.TargetType is { } linksToType ? Id(linksToType) : null,
                    field.TargetGroup is { } linksToGroup ? Id(linksToGroup) : null,
                    work.BaseVersion);
                return work.Action == AiChangeAction.Create
                    ? Made<EntityTypeResponse>(
                        await EntityTypeEndpoints.AddFieldCoreAsync(db, universeId, ofType, defined, cancellationToken),
                        detail => detail.Fields.Single(added => added.Name == field.Name).Id)
                    : Done(await EntityTypeEndpoints.UpdateFieldCoreAsync(universeId, ofType, target!.Value, defined, db, cancellationToken), target);

            case GroupValues group:
                return work.Action == AiChangeAction.Create
                    ? Made<EntityTypeGroupResponse>(
                        await EntityTypeGroupEndpoints.CreateCoreAsync(db, universeId, group.Name, group.FamilyTreeEnabled, cancellationToken),
                        detail => detail.Id)
                    : Done(await EntityTypeGroupEndpoints.UpdateCoreAsync(db, universeId, target!.Value, group.Name, group.FamilyTreeEnabled, cancellationToken), target);

            case RelationshipKindValues kind:
                var described = new RelationshipTypeRequest(kind.Name, kind.InverseName, kind.Symmetric, kind.Description, null, kind.Constraints, kind.FamilySemantic);
                return work.Action == AiChangeAction.Create
                    ? Made<RelationshipTypeResponse>(await RelationshipTypeEndpoints.CreateCoreAsync(db, universeId, described, cancellationToken), detail => detail.Id)
                    : Done(await RelationshipTypeEndpoints.UpdateCoreAsync(db, universeId, target!.Value, described, cancellationToken), target);

            case ChronologyValues reckoning:
                // Each half through its own screen's write: the periods under the gate they are always under, the calendar as
                // it is saved by hand. Only what changed is written.
                var was = (ChronologyValues)work.Before!;
                if (!AiChangeSnapshots.Same(was.Eras, reckoning.Eras)
                    && await Chronology.ChronologyEndpoints.UpdateCoreAsync(
                        universeId,
                        new Chronology.ChronologyRequest([.. reckoning.Eras.Select(era => new Chronology.ChronologyEraRequest(era.Id, era.Name, era.Abbreviation, era.Direction, era.Label))]),
                        db,
                        cancellationToken) is var periods
                    && !Succeeded(periods))
                {
                    return (null, periods);
                }

                if (reckoning.Months is { } months && !AiChangeSnapshots.Same(was.Months, months))
                {
                    return Done(
                        await Chronology.ChronologyCalendarEndpoints.SaveCoreAsync(
                            db,
                            universeId,
                            new Chronology.ChronologyCalendarRequest([.. months.Select(month => new Chronology.ChronologyCalendarMonthRequest(month.Id, month.Name, month.Abbreviation, month.Days))]),
                            cancellationToken),
                        universeId);
                }

                return (universeId, null);

            case TermValues term:
                return work.Action == AiChangeAction.Create
                    ? Made<ValidationTermResponse>(await ValidationTermEndpoints.CreateCoreAsync(db, universeId, new ValidationTermRequest(term.Kind, term.Name), cancellationToken), detail => detail.Id)
                    : Done(await ValidationTermEndpoints.RenameCoreAsync(db, universeId, target!.Value, new ValidationTermRenameRequest(term.Name), cancellationToken), target);

            case MediaValues media:
                return await AttachAsync(db, clock, universeId, approverId, work, media, holds.GetValueOrDefault(work.OperationId), cancellationToken);

            case ProgressionValues progression:
                // The Progression page's own save, over the version staged against; its new items keep the ids staging gave them.
                return Done(
                    await Progression.ProgressionEndpoints.WriteAsync(
                        db,
                        universeId,
                        progression.EntityId,
                        progression.Form.ToRequest(work.BaseVersion),
                        EntityRevisionKind.Edited,
                        null,
                        approverId,
                        cancellationToken,
                        givenIds: true),
                    progression.EntityId);

            case LoreValues lore:
                var entry = new EntityRequest(
                    lore.TypeId,
                    lore.Name,
                    lore.Summary,
                    lore.CanonStatus,
                    lore.Aliases,
                    lore.Tags,
                    [.. lore.Fields.Select(field => new FieldValueInput(
                        field.FieldId, field.Text, field.Number, field.Boolean, field.Date, field.OptionIds, field.Entry is { } link ? Id(link) : null, field.EraId))],
                    work.BaseVersion);
                if (work.Action == AiChangeAction.Create)
                {
                    var (entity, refused) = await EntityEndpoints.CreateEntryAsync(
                        db, universeId, entry, approverId, cancellationToken, entityId: NewEntryId(work));
                    return (entity?.Id, refused);
                }

                return Done(await EntityEndpoints.UpdateCoreAsync(universeId, target!.Value, entry, approverId, db, cancellationToken), target);

            case RelationshipValues relationship:
                var link = new RelationshipRequest(
                    relationship.TypeId, Id(relationship.Source), Id(relationship.Target), relationship.CanonStatus, relationship.StartDate, relationship.EndDate, relationship.Notes);
                return work.Action == AiChangeAction.Create
                    ? Made<RelationshipDetail>(await RelationshipEndpoints.CreateCoreAsync(universeId, link, db, cancellationToken), detail => detail.Id)
                    : Done(await RelationshipEndpoints.UpdateCoreAsync(universeId, target!.Value, link, db, cancellationToken), target);

            case StoryValues story:
                var told = new StoryRequest(story.Title, story.Premise, story.Status, work.BaseVersion);
                return work.Action == AiChangeAction.Create
                    ? Made<StoryDetail>(await StoryEndpoints.CreateCoreAsync(db, universeId, told, cancellationToken), detail => detail.Id)
                    : Done(await StoryEndpoints.UpdateCoreAsync(db, universeId, target!.Value, told, cancellationToken), target);

            case ChapterValues chapter:
                var arcId = chapter.Arc is { } inArc ? Id(inArc) : (Guid?)null;
                var section = new ChapterRequest(chapter.Title, chapter.Summary, chapter.Notes, arcId);
                if (work.Action == AiChangeAction.Create)
                {
                    return Made<ChapterResponse>(await ChapterEndpoints.CreateCoreAsync(db, universeId, Id(chapter.Story), section, cancellationToken), detail => detail.Id);
                }

                var edited = Done(await ChapterEndpoints.UpdateCoreAsync(db, universeId, Id(chapter.Story), target!.Value, section, cancellationToken), target);

                // Moved only when the AI changed the arc: a move places the chapter last in its arc. A change stored before
                // arcs could be proposed holds none on either side, so it never moves one.
                return edited.Problem is null && chapter.Arc != (work.Before as ChapterValues)?.Arc
                    ? Done(await ChapterEndpoints.MoveToArcCoreAsync(db, universeId, Id(chapter.Story), target.Value, arcId, cancellationToken), target)
                    : edited;

            case SceneValues scene:
                var shown = new SceneRequest(
                    scene.Title,
                    scene.Summary,
                    scene.Notes,
                    scene.PointOfView is { } pov ? Id(pov) : null,
                    scene.Date,
                    [.. scene.Lore.Select(Id)],
                    scene.Chapter is { } inChapter ? Id(inChapter) : null,
                    work.BaseVersion,
                    scene.Beats?.Select(beat => new SceneBeatInput(beat.Title, beat.Note)).ToList());
                return work.Action == AiChangeAction.Create
                    ? Made<SceneResponse>(await SceneEndpoints.CreateCoreAsync(db, universeId, Id(scene.Story), shown, cancellationToken), detail => detail.Id)
                    : Done(await SceneEndpoints.UpdateCoreAsync(db, universeId, Id(scene.Story), target!.Value, shown, cancellationToken), target);

            case ManuscriptValues manuscript:
                var sceneId = Id(manuscript.Scene);
                var storyId = manuscript.StoryId ?? await db.Scenes.Where(row => row.Id == sceneId).Select(row => row.StoryId).SingleAsync(cancellationToken);
                var (current, _) = (await AiChangeSnapshots.ManuscriptAsync(db, sceneId, cancellationToken))!.Value;
                var content = manuscript.Append ? AiChangeText.Appended(current, manuscript.Text) : manuscript.Text;
                return Done(
                    await SceneManuscriptEndpoints.SaveCoreAsync(db, universeId, storyId, sceneId, new SceneManuscriptRequest(content, work.BaseVersion), approverId, cancellationToken),
                    sceneId);

            case TimelineValues moment:
                // A change from before issue 45 holds no stories or details, and keeps what is stored (ADR 0048).
                var dated = AiChangeRequests.Moment(
                    moment,
                    [.. moment.Participants.Select(Id)],
                    moment.Stories is { } stories ? [.. stories.Select(Id)] : null,
                    moment.Stories is null
                        ? null
                        : new TimelineValidationRequest(moment.Details?.EventKindId, moment.Details?.MethodId, moment.Details?.Participant is { } participant ? Id(participant) : null));
                return work.Action == AiChangeAction.Create
                    ? Made<TimelineEntryResponse>(await TimelineEndpoints.CreateCoreAsync(universeId, dated, db, cancellationToken), detail => detail.Id)
                    : Done(await TimelineEndpoints.UpdateCoreAsync(universeId, target!.Value, dated, db, cancellationToken), target);

            default:
                throw new InvalidOperationException("An AI change of an unknown shape.");
        }
    }

    /// <summary>
    /// A quarantined picture attached through its upload's own commit (ADR 0062): the objects already stored under the
    /// picture's keys become its image row's, and the quarantine row goes in the same transaction; a profile picture already
    /// there is replaced (#445). The entry gone meanwhile, the appearance gone or full, or storage out of room refuses the approval whole; the picture stays
    /// in quarantine for the change to be rejected or approved again.
    /// </summary>
    private static async Task<(Guid? Id, IResult? Problem)> AttachAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        Guid universeId,
        string approverId,
        AiChangeWork work,
        MediaValues media,
        StorageHold? hold,
        CancellationToken cancellationToken)
    {
        var staged = await db.AiChangeMedia.FirstOrDefaultAsync(row => row.OperationId == work.OperationId && row.UniverseId == universeId, cancellationToken);
        if (staged is null)
        {
            return (null, Refused(AiChangeCodes.AwaitingUpload, "Picture not uploaded", "The picture hasn't been uploaded."));
        }

        bool attached;
        try
        {
            attached = media.FieldId is { } fieldId
                ? await EntityFieldAudioEndpoints.AttachStagedAsync(
                    db,
                    clock,
                    universeId,
                    new EntityFieldAudio
                    {
                        EntityId = media.EntityId,
                        FieldDefinitionId = fieldId,
                        AssetId = staged.AssetId,
                        ObjectKey = staged.OriginalKey,
                        ContentType = staged.ContentType,
                        FileName = staged.FileName,
                        ByteSize = staged.ByteSize,
                        UploadedAt = staged.UploadedAt,
                    },
                    hold,
                    cancellationToken)
                : media.AppearanceId is { } appearanceId
                ? await AppearanceImageEndpoints.AttachAsync(
                    db,
                    clock,
                    appearanceId,
                    new EntityAppearanceImage
                    {
                        Id = staged.AssetId,
                        OriginalKey = staged.OriginalKey,
                        ThumbnailKey = staged.ThumbnailKey,
                        ContentType = staged.ContentType,
                        FileName = staged.FileName,
                        Width = staged.Width,
                        Height = staged.Height,
                        ByteSize = staged.ByteSize,
                        UploadedAt = staged.UploadedAt,
                    },
                    hold,
                    cancellationToken)
                : await EntityImageEndpoints.AttachStagedAsync(
                    db,
                    clock,
                    universeId,
                    media.EntityId,
                    new EntityImage
                    {
                        AssetId = staged.AssetId,
                        ThumbnailId = staged.ThumbnailId,
                        OriginalKey = staged.OriginalKey,
                        ThumbnailKey = staged.ThumbnailKey,
                        ContentType = staged.ContentType,
                        FileName = staged.FileName,
                        Width = staged.Width,
                        Height = staged.Height,
                        ByteSize = staged.ByteSize,
                        UploadedAt = staged.UploadedAt,
                        CropX = staged.CropX,
                        CropY = staged.CropY,
                        CropWidth = staged.CropWidth,
                        CropHeight = staged.CropHeight,
                    },
                    hold,
                    approverId,
                    cancellationToken);
        }
        catch (StorageQuotaExceededException)
        {
            return (null, Refused(StorageQuota.ExceededCode, "Not enough storage.", "The universe owner's storage has no room for this picture."));
        }

        if (!attached)
        {
            return (null, Refused(
                AiChangeCodes.ChangedSince,
                "Changed since the proposal",
                media.IsAudio
                    ? "The entry was trashed or its Audio field removed since, so this MP3 wasn't attached."
                    : media.AppearanceId is null
                    ? "The entry was trashed since, so this picture wasn't attached."
                    : "The appearance was removed or its gallery filled up since, so this picture wasn't attached."));
        }

        db.AiChangeMedia.Remove(staged);
        await db.SaveChangesAsync(cancellationToken);
        return (staged.AssetId, null);
    }

    /// <summary>A whole order through its container's own order route, every item resolved to a real id.</summary>
    private static async Task<IResult> ReorderAsync(
        LorEvolveDbContext db,
        Guid universeId,
        AiChangeResource resource,
        OrderValues order,
        Func<AiRef, Guid> id,
        CancellationToken cancellationToken)
    {
        List<Guid> items = [.. order.Items.Select(id)];
        return resource switch
        {
            AiChangeResource.Chapter => await ChapterEndpoints.ReorderCoreAsync(db, universeId, id(order.Story), new ChapterOrderRequest(items), cancellationToken),
            AiChangeResource.Scene => await SceneEndpoints.ReorderCoreAsync(
                db, universeId, id(order.Story), new SceneOrderRequest(items, order.Chapter is { } chapter ? id(chapter) : null), cancellationToken),
            _ => await PlotArcEndpoints.ReorderCoreAsync(db, universeId, id(order.Story), new PlotArcOrderRequest(items), cancellationToken),
        };
    }

    /// <summary>
    /// A System's rule list made the proposed one: each stored link the list leaves out is unlinked, then each listed rule is
    /// linked at its place, so the order follows the list. A rule already at its place is left alone. The first refusal is
    /// returned, and the approval rolls back with it.
    /// </summary>
    private static async Task<IResult?> RelinkAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid systemId,
        List<Guid> ruleIds,
        CancellationToken cancellationToken)
    {
        var linked = await db.LoreSystemRules.AsNoTracking()
            .Where(link => link.SystemId == systemId)
            .Select(link => new { link.RuleId, link.SortOrder })
            .ToListAsync(cancellationToken);

        foreach (var gone in linked.Where(link => !ruleIds.Contains(link.RuleId)))
        {
            var unlinked = await SystemEndpoints.UnlinkCoreAsync(db, universeId, systemId, gone.RuleId, cancellationToken);
            if (!Succeeded(unlinked))
            {
                return unlinked;
            }
        }

        for (var place = 0; place < ruleIds.Count; place++)
        {
            var ruleId = ruleIds[place];
            if (linked.Any(link => link.RuleId == ruleId && link.SortOrder == place))
            {
                continue;
            }

            var made = await SystemEndpoints.LinkCoreAsync(db, universeId, systemId, ruleId, place, cancellationToken);
            if (!Succeeded(made))
            {
                return made;
            }
        }

        return null;
    }

    private static (Guid? Id, IResult? Problem) Done(IResult result, Guid? id) => Succeeded(result) ? (id, null) : (null, result);

    private static (Guid? Id, IResult? Problem) Made<T>(IResult result, Func<T, Guid> id) =>
        Succeeded(result) && result is IValueHttpResult { Value: T made } ? (id(made), null) : (null, result);

    private static bool Succeeded(IResult result) =>
        result is not IStatusCodeHttpResult { StatusCode: { } status } || status is >= 200 and < 300;

    /// <summary>A write path refused one change: the whole approval is rolled back, and the refusal names that change.</summary>
    private static IResult CommitRefused(AiChangeWork work, IResult refusal)
    {
        var details = refusal switch
        {
            ProblemHttpResult problem => problem.ProblemDetails,
            ValidationProblem validation => validation.ProblemDetails,
            _ => null,
        };

        var reasons = details is Microsoft.AspNetCore.Http.HttpValidationProblemDetails validationDetails
            ? validationDetails.Errors.SelectMany(error => error.Value).ToList()
            : details?.Detail is { } detail ? [detail] : ["That item isn't there any more."];

        return Refused(
            details?.Extensions.TryGetValue("code", out var code) == true && code?.ToString() == CanonPromotionGate.BlockedCode
                ? CanonPromotionGate.BlockedCode
                : AiChangeCodes.CommitRefused,
            "Not applied",
            $"LorEvolve refused \"{work.Key}\", so nothing was applied: {string.Join(" ", reasons)}",
            new Dictionary<string, object?> { ["operationId"] = work.OperationId, ["key"] = work.Key, ["reasons"] = reasons });
    }

    // ---------- Rejecting and editing ----------

    /// <summary>
    /// Rejects pending changes - and every pending change that needs one of them, which could never be applied without it.
    /// Touches nothing in the universe. A reviewer rejects any; the person it was staged for may withdraw their own.
    /// </summary>
    public static async Task<IResult> RejectAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        Guid universeId,
        Guid proposalId,
        string userId,
        UniverseRole role,
        AiChangeRejectRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var proposal = await db.AiChangeProposals
            .Include(row => row.Operations)
            .FirstOrDefaultAsync(row => row.Id == proposalId && row.UniverseId == universeId, cancellationToken);
        var mayReview = AiChangePermissions.MayReview(role);
        if (proposal is null || (!mayReview && proposal.ProposedByUserId != userId) || !AiChangeViews.MayRead(proposal, userId))
        {
            return Results.NotFound();
        }

        if (proposal.Status != AiChangeProposalStatus.Open)
        {
            return Refused(AiChangeCodes.NotOpen, "This proposal is closed", "Nothing in it is waiting for a decision.");
        }

        var pending = proposal.Operations.Where(operation => operation.Status == AiChangeOperationStatus.Pending).ToList();
        var chosen = request.All
            ? pending
            : pending.Where(operation => request.OperationIds?.Contains(operation.Id) == true).ToList();

        if (chosen.Count == 0 || (!request.All && chosen.Count != (request.OperationIds?.Distinct().Count() ?? 0)))
        {
            return Refused(AiChangeCodes.AlreadyDecided, "Already decided", "Those changes aren't waiting for a decision any more.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var rejected = chosen.Select(operation => operation.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var operation in chosen)
        {
            Decide(operation, userId, now, null);
        }

        // Whatever needs a rejected change goes with it, however far down.
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var operation in proposal.Operations.Where(operation => operation.Status == AiChangeOperationStatus.Pending))
            {
                var needs = System.Text.Json.JsonSerializer.Deserialize<List<string>>(operation.DependsOn, AiChangeJson.Options) ?? [];
                if (needs.Any(rejected.Contains))
                {
                    Decide(operation, userId, now, "needs_rejected");
                    rejected.Add(operation.Key);
                    grew = true;
                }
            }
        }

        Close(proposal, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(await AiChangeViews.ReadAsync(db, universeId, proposalId, userId, role, cancellationToken));
    }

    /// <summary>
    /// A reviewer's edit to one pending change: only the plain values the review offers, checked again exactly as staging
    /// checks them, over the revision the reviewer was shown. The proposal's revision moves on, so an approval prepared
    /// before the edit is refused rather than applying what nobody reviewed.
    /// </summary>
    public static async Task<IResult> EditAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid proposalId,
        Guid operationId,
        string userId,
        UniverseRole role,
        AiChangeEditRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Values is not { } values || request.Revision is not { } revision)
        {
            return Problems.Field("values", "Send the new values and the proposal's revision.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var proposal = await db.AiChangeProposals
            .Include(row => row.Operations)
            .FirstOrDefaultAsync(row => row.Id == proposalId && row.UniverseId == universeId, cancellationToken);
        var row = proposal?.Operations.FirstOrDefault(operation => operation.Id == operationId);
        if (proposal is null || row is null || !AiChangeViews.MayRead(proposal, userId) || !AiChangePermissions.MayReview(role))
        {
            return Results.NotFound();
        }

        if (proposal.Status != AiChangeProposalStatus.Open || row.Status != AiChangeOperationStatus.Pending)
        {
            return Refused(AiChangeCodes.AlreadyDecided, "Already decided", "This change isn't waiting for a decision any more.");
        }

        if (proposal.Revision != revision)
        {
            return Refused(AiChangeCodes.ProposalChanged, "Proposal changed", "Someone edited these changes after you opened them. Review them again.");
        }

        var works = proposal.Operations.OrderBy(operation => operation.Sequence).Select(AiChangeWork.From).ToList();
        var work = works.Single(candidate => candidate.OperationId == operationId);
        if (Edited(work.Proposed, values) is not { } edited)
        {
            return Problems.Field("values", "This change has nothing that can be edited here.");
        }

        work.Proposed = edited;
        await new AiChangeChecker(db, universeId, proposal.ProposedByUserId).CheckAsync(works, cancellationToken);
        if (work.IsConflict)
        {
            return Refused(AiChangeCodes.CannotApprove, "Can't be edited", "This changed in LorEvolve after the AI suggested it, so it can only be rejected.");
        }

        if (work.Issues.Count > 0)
        {
            return Results.ValidationProblem(
                work.Issues.GroupBy(issue => issue.Field ?? "values").ToDictionary(group => group.Key, group => group.Select(issue => issue.Message).ToArray()));
        }

        if (work.Action == AiChangeAction.Update && AiChangeSnapshots.Same(work.Before, edited))
        {
            return Problems.Field("values", "With that edit, this change wouldn't change anything. Reject it instead.");
        }

        row.Proposed = AiChangeJson.Write(edited);
        proposal.Revision++;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(await AiChangeViews.ReadAsync(db, universeId, proposalId, userId, role, cancellationToken));
    }

    /// <summary>The values with the review's edits applied: a value left out stays, an empty text clears an optional one.</summary>
    private static object? Edited(object proposed, AiChangeEditable values)
    {
        static string? Optional(string? edit, string? stored) => edit is null ? stored : string.IsNullOrWhiteSpace(edit) ? null : edit.Trim();
        static string Required(string? edit, string stored) => edit?.Trim() ?? stored;

        return proposed switch
        {
            LoreValues lore => lore with
            {
                Name = Required(values.Name, lore.Name),
                Summary = Optional(values.Summary, lore.Summary),
                CanonStatus = values.CanonStatus ?? lore.CanonStatus,
            },
            StoryValues story => story with { Title = Required(values.Title, story.Title), Premise = Optional(values.Premise, story.Premise) },
            ChapterValues chapter => chapter with
            {
                Title = Required(values.Title, chapter.Title),
                Summary = Optional(values.Summary, chapter.Summary),
                Notes = Optional(values.Notes, chapter.Notes),
            },
            SceneValues scene => scene with
            {
                Title = Required(values.Title, scene.Title),
                Summary = Optional(values.Summary, scene.Summary),
                Notes = Optional(values.Notes, scene.Notes),
            },
            RelationshipValues relationship => relationship with
            {
                Notes = Optional(values.Notes, relationship.Notes),
                CanonStatus = values.CanonStatus ?? relationship.CanonStatus,
            },
            TimelineValues moment => moment with
            {
                Title = Required(values.Title, moment.Title),
                Description = Optional(values.Description, moment.Description),
                CanonStatus = values.CanonStatus ?? moment.CanonStatus,
            },
            ManuscriptValues manuscript => manuscript with { Text = values.Text ?? manuscript.Text },
            PlotArcValues arc => arc with
            {
                Title = Required(values.Title, arc.Title),
                Description = Optional(values.Description, arc.Description),
                Notes = Optional(values.Notes, arc.Notes),
            },
            SystemRuleValues systemRule => systemRule with
            {
                Title = Required(values.Title, systemRule.Title),
                Description = values.Description is null ? systemRule.Description : values.Description.Trim().Length == 0 ? string.Empty : values.Description,
            },
            LoreSystemValues loreSystem => loreSystem with
            {
                Name = Required(values.Name, loreSystem.Name),
                Summary = values.Summary is null ? loreSystem.Summary : values.Summary.Trim().Length == 0 ? string.Empty : values.Summary,
            },
            WorldRuleValues rule => rule with
            {
                Title = Required(values.Title, rule.Title),
                Description = values.Description is null ? rule.Description : values.Description.Trim().Length == 0 ? string.Empty : values.Description,
            },
            IdeaValues idea => idea with
            {
                Title = Required(values.Title, idea.Title),
                Body = values.Text is null ? idea.Body : values.Text.Trim().Length == 0 ? string.Empty : values.Text,
            },
            _ => null,
        };
    }

    // ---------- Shared ----------

    private static void Decide(AiChangeOperation operation, string userId, DateTime now, string? note)
    {
        operation.Status = AiChangeOperationStatus.Rejected;
        operation.ResolvedByUserId = userId;
        operation.ResolvedAt = now;
        operation.ResolutionNote = note;
    }

    /// <summary>The proposal's status from its changes: open while any waits; then approved, partly approved or rejected.</summary>
    private static void Close(AiChangeProposal proposal, DateTime now)
    {
        var statuses = proposal.Operations.Select(operation => operation.Status).ToList();
        if (statuses.Contains(AiChangeOperationStatus.Pending))
        {
            proposal.Status = AiChangeProposalStatus.Open;
            return;
        }

        proposal.Status = statuses.All(status => status == AiChangeOperationStatus.Committed)
            ? AiChangeProposalStatus.Approved
            : statuses.Contains(AiChangeOperationStatus.Committed)
                ? AiChangeProposalStatus.PartiallyApproved
                : AiChangeProposalStatus.Rejected;
        proposal.ClosedAt = now;
    }

    private static List<AiChangeReceiptLine> Receipt(IEnumerable<AiChangeOperation> applied) =>
        [.. applied.Select(operation => new AiChangeReceiptLine(operation.Id, operation.Key, operation.Resource, operation.Action, operation.ResultId))];

    private static IResult Refused(string code, string title, string detail, Dictionary<string, object?>? more = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in more ?? [])
        {
            extensions[key] = value;
        }

        return Results.Problem(title: title, detail: detail, statusCode: StatusCodes.Status409Conflict, extensions: extensions);
    }
}

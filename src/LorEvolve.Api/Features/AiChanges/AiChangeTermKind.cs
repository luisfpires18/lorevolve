using LorEvolve.Api.Data;
using LorEvolve.Api.Features.RuleValidation;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.AiChanges;

/// <summary>
/// <c>event_kind</c> and <c>method</c> (ADR 0062): a new name or a rename, never removed. Held to the Types screen's name
/// rules and unique per kind in the universe and in the batch; written through <see cref="ValidationTermEndpoints"/>.
/// </summary>
internal sealed class AiChangeTermKind : IAiChangeKind
{
    public AiChangeResource Resource => AiChangeResource.ValidationTerm;

    public async Task CheckAsync(LorEvolveDbContext db, Guid universeId, AiChangeWork work, IReadOnlyList<AiChangeWork> works, CancellationToken cancellationToken)
    {
        var term = (TermValues)work.Proposed;
        if (work.Action == AiChangeAction.Update)
        {
            var stored = await AiChangeSnapshots.TermAsync(db, universeId, work.TargetId!.Value, cancellationToken);
            if (stored is null)
            {
                work.Problem(AiChangeCodes.NotFound, "This event kind or method isn't in this universe any more.");
                return;
            }

            if (!AiChangeSnapshots.Same(stored, work.Before))
            {
                work.Conflict("Someone renamed this after the AI suggested this change, so it can't be applied. Reject it, or ask for the change again.");
            }
        }

        work.Problems(ValidationTermEndpoints.ValidateName(term.Name, term.Kind));
        var normalized = ValidationTerm.Normalize(term.Name);
        if (await db.ValidationTerms.AsNoTracking().AnyAsync(
                other => other.UniverseId == universeId && other.Kind == term.Kind && other.NormalizedName == normalized && other.Id != work.TargetId,
                cancellationToken))
        {
            work.Problem(AiChangeCodes.Duplicate, $"This universe already has {(term.Kind == ValidationTermKind.EventKind ? "an event kind" : "a method")} called {term.Name}.", "name");
        }
        else if (AiChangeChecker.Earlier(works, work, AiChangeResource.ValidationTerm).Any(other => other.Proposed is TermValues earlier
                     && earlier.Kind == term.Kind
                     && ValidationTerm.Normalize(earlier.Name) == normalized))
        {
            work.Problem(AiChangeCodes.Duplicate, $"Another change in this proposal also names {term.Name}.", "name");
        }
    }

    public async Task<(Guid? Id, IResult? Problem)> CommitAsync(LorEvolveDbContext db, Guid universeId, AiChangeWork work, CancellationToken cancellationToken)
    {
        var term = (TermValues)work.Proposed;
        var target = work.TargetId;
        return work.Action == AiChangeAction.Create
            ? AiChangeCommit.Made<ValidationTermResponse>(await ValidationTermEndpoints.CreateCoreAsync(db, universeId, new ValidationTermRequest(term.Kind, term.Name), cancellationToken), detail => detail.Id)
            : AiChangeCommit.Done(await ValidationTermEndpoints.RenameCoreAsync(db, universeId, target!.Value, new ValidationTermRenameRequest(term.Name), cancellationToken), target);
    }

    public string Describe(AiChangeWork work, Action<string, string?, string?> line)
    {
        var term = (TermValues)work.Proposed;
        var old = work.Before as TermValues;
        var noun = term.Kind == ValidationTermKind.EventKind ? "event kind" : "method";
        line("Name", old?.Name, term.Name);
        return work.Action == AiChangeAction.Create ? $"New {noun}: {term.Name}" : $"Rename {noun} {old?.Name ?? term.Name}";
    }
}

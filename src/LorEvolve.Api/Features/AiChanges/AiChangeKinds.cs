using LorEvolve.Api.Data;

namespace LorEvolve.Api.Features.AiChanges;

/// <summary>
/// One resource kind an AI may change, with its check, its write at approval and its review lines together, so a new kind
/// is one new class added to <see cref="AiChangeKinds"/>. Removals and reorders stay with the shared paths, which run first.
/// </summary>
internal interface IAiChangeKind
{
    AiChangeResource Resource { get; }

    /// <summary>The kind's own validators, run at staging, on every read and inside every approval.</summary>
    Task CheckAsync(LorEvolveDbContext db, Guid universeId, AiChangeWork work, IReadOnlyList<AiChangeWork> works, CancellationToken cancellationToken);

    /// <summary>The change through the kind's own write path, as the approver: the id made or changed, or its refusal.</summary>
    Task<(Guid? Id, IResult? Problem)> CommitAsync(LorEvolveDbContext db, Guid universeId, AiChangeWork work, CancellationToken cancellationToken);

    /// <summary>The review's title for the change; its before and after lines go through <paramref name="line"/>.</summary>
    string Describe(AiChangeWork work, Action<string, string?, string?> line);
}

/// <summary>
/// The kinds that carry their own check, commit and view. A resource not listed here is still dispatched by the switches in
/// <c>AiChangeChecker</c>, <c>AiChangeCommit</c> and <c>AiChangeViews</c>.
/// </summary>
internal static class AiChangeKinds
{
    private static readonly Dictionary<AiChangeResource, IAiChangeKind> ByResource =
        new IAiChangeKind[] { new AiChangeTermKind() }.ToDictionary(kind => kind.Resource);

    public static IAiChangeKind? Find(AiChangeResource resource) => ByResource.GetValueOrDefault(resource);
}

using LorEvolve.Api.Features.Trash;
using static LorEvolve.Api.Tests.CollaborationTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>The Trash type recovery routes (#610): reading what a trashed entry holds and the two writes, Manage Trash and Edit.</summary>
public sealed partial class UniverseAccessMatrixTests
{
    private static Call[] TypeRecoveryCalls(string t, SharedWorld w) =>
    [
        new("type recovery preview", Get, $"{t}/{w.Trash.Entry}/type-recovery", May.Edit),
        new("type recovery new type", Post, $"{t}/{w.Trash.Entry}/type-recovery/type", May.Edit, Json(new TrashRecoveryTypeRequest("Recovered"))),
        new("type recovery restore", Post, $"{t}/{w.Trash.Entry}/type-recovery/restore", May.Edit, Json(new TrashRecoveryRestoreRequest(w.CharacterType, []))),
    ];
}

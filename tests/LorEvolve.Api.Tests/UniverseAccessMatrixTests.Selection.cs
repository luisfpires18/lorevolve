namespace LorEvolve.Api.Tests;

/// <summary>The Select all reads (LOREX-139): every matching id, asked by the capability their bulk action asks (Manage Trash).</summary>
public sealed partial class UniverseAccessMatrixTests
{
    private static Call[] SelectionCalls(string u, string t) =>
    [
        new("entry ids", Get, $"{u}/entities/ids", May.Edit),
        new("trash keys", Get, $"{t}/keys", May.Edit),
    ];
}

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// Which backup format versions this build restores. See ADR 0032.
///
/// Every version LorEvolve has ever written, 1 to 18: each one's shape is a subset of the next, each
/// member that was added reads as null in a file from before it, and ADR 0014 records what every
/// change re-meant, so each older file normalizes into the current shape without a guess.
///
/// <see cref="MaxVersion"/> is its own number rather than <see cref="UniverseBackup.CurrentVersion"/>
/// on purpose. The export moving to version 13 does not teach the importer what 13 means, so a
/// test holds the two equal and a bump fails it until someone has taught the importer.
/// </summary>
public static class BackupFormatSupport
{
    public const int MinVersion = 1;

    public const int MaxVersion = 64;

    /// <summary>Versions 1 and 2 were a single JSON file; from 3 a backup is a ZIP holding it (ADR 0014).</summary>
    public const int FirstArchiveVersion = 3;
}

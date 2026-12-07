using LorEvolve.Api.Features.ProjectEntities;

namespace LorEvolve.Api.Features.Restore;

internal sealed partial class UniverseRestore
{
    /// <summary>
    /// An older file's Film and Series rows become nodes (#670). Runs after the restore has committed, so nothing may
    /// throw: the universe is saved, and rows left behind are converted at the next start.
    /// </summary>
    private async Task ConvertLegacyCinemaAsync(Guid universeId)
    {
        try
        {
            await CinemaLegacyBackfill.RunAsync(db, logger, universeId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            LogCinemaConversionFailed(logger, exception, universeId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The legacy Film and Series rows of restored universe {UniverseId} were not converted.")]
    private static partial void LogCinemaConversionFailed(ILogger logger, Exception exception, Guid universeId);
}

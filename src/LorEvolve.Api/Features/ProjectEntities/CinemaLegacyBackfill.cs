using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// Converts every Film and Series that still has legacy rows, once, before the first request is served (#670). One
/// transaction per project: a failure keeps that project's rows, is logged and does not stop the next one. One query
/// when there is nothing to do.
/// </summary>
public sealed partial class CinemaLegacyBackfill(
    LorEvolveDatabaseInitializer database,
    IServiceScopeFactory scopes,
    ILogger<CinemaLegacyBackfill> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await database.EnsureSchemaAsync(cancellationToken);

        await using var scope = scopes.CreateAsyncScope();
        await RunAsync(scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>(), logger, null, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <param name="universeId">Null converts every universe, as at startup.</param>
    internal static async Task RunAsync(
        LorEvolveDbContext db, ILogger logger, Guid? universeId, CancellationToken cancellationToken)
    {
        var projects = await db.CreativeProjects.AsNoTracking()
            .Where(project => (project.Kind == ProjectKind.Film || project.Kind == ProjectKind.Series)
                && (universeId == null || project.UniverseId == universeId)
                && db.ProjectSeasons.Any(season => season.ProjectId == project.Id))
            .OrderBy(project => project.Id)
            .ToListAsync(cancellationToken);
        var failed = 0;

        foreach (var project in projects)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await CinemaLegacyConversion.ConvertProjectAsync(db, project, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The disposed transaction rolled the project back; its tracked changes must not follow the next one.
                failed++;
                LogFailed(logger, exception, project.Id, exception.Message);
            }

            db.ChangeTracker.Clear();
        }

        LogRun(logger, projects.Count - failed, failed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Legacy Film and Series structure: {Converted} projects converted, {Failed} failed.")]
    private static partial void LogRun(ILogger logger, int converted, int failed);

    [LoggerMessage(Level = LogLevel.Error, Message = "Cinema project {ProjectId} was not converted, its legacy rows are kept: {Reason}")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid projectId, string reason);
}

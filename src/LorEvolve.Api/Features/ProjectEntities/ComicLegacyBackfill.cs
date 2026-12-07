using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// Converts every Comic that still has legacy rows, once, before the first request is served (#666). One transaction per
/// project: a failure keeps that project's rows, is logged and does not stop the next one. One query when there is
/// nothing to do.
/// </summary>
public sealed partial class ComicLegacyBackfill(
    LorEvolveDatabaseInitializer database,
    IServiceScopeFactory scopes,
    ILogger<ComicLegacyBackfill> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await database.EnsureSchemaAsync(cancellationToken);

        await using var scope = scopes.CreateAsyncScope();
        await RunAsync(scope.ServiceProvider.GetRequiredService<LorEvolveDbContext>(), logger, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static async Task RunAsync(LorEvolveDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        var projects = await db.CreativeProjects.AsNoTracking()
            .Where(project => project.Kind == ProjectKind.Comic
                && db.ProjectSeasons.Any(season => season.ProjectId == project.Id))
            .OrderBy(project => project.Id)
            .ToListAsync(cancellationToken);

        foreach (var project in projects)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await ComicLegacyConversion.ConvertProjectAsync(db, project, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                LogConverted(logger, project.Id);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The disposed transaction rolled the project back; its tracked changes must not follow the next one.
                LogFailed(logger, exception, project.Id);
            }

            db.ChangeTracker.Clear();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Converted the legacy structure of Comic project {ProjectId}.")]
    private static partial void LogConverted(ILogger logger, Guid projectId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Comic project {ProjectId} was not converted; its legacy rows are kept.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid projectId);
}

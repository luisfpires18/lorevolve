using LorEvolve.Api.Data;

namespace LorEvolve.Api.Features.ProjectEntities;

internal static class SortPlaces
{
    /// <summary>
    /// Gives an ordered list the places 0, 1, 2. For lists whose index is not unique, so this writes straight through
    /// rather than parking the rows first the way <see cref="Stories.PlotOrder"/> has to.
    /// </summary>
    internal static async Task PlaceAsync<T>(
        LorEvolveDbContext db,
        List<T> ordered,
        Func<T, int> read,
        Action<T, int> write,
        CancellationToken cancellationToken)
    {
        if (ordered.Select((item, index) => read(item) == index).All(inPlace => inPlace))
        {
            return;
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            write(ordered[index], index);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

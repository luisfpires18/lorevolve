namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// Makes a Comic's level list able to hold its legacy chapters, pages and panels (#666, ADR 0074 amended). Every step
/// only widens what the rules allow (an inserted level is optional, a flag only turns optional), so no existing node
/// is stranded. Saved levels keep their id, key, label and order.
/// </summary>
public static class ComicLegacyLevels
{
    private static readonly string[] UnitKeys = ["chapter", "issue", "episode"];

    /// <summary>The level a legacy chapter becomes, the list that holds it, and whether the list had to change.</summary>
    public sealed record Fitted(string UnitKey, IReadOnlyList<ProjectLevels.ResolvedLevel> Levels, bool Changed);

    /// <summary>The unit is the level directly above <c>page</c> when it is an issue, chapter or episode; otherwise one
    /// is inserted there. Throws when no list that only widens can hold the rows.</summary>
    public static Fitted Fit(Guid projectId, IReadOnlyList<ProjectLevels.ResolvedLevel> levels)
    {
        var next = levels.ToList();
        var changed = false;

        int At(string key) => next.FindIndex(level => level.Key == key);

        void Insert(int at, string key)
        {
            next.Insert(at, new(ProjectLevels.DefaultId(projectId, key), key, null, IsOptional: true));
            changed = true;
        }

        void MakeOptional(int from, int before)
        {
            for (var i = from; i < before; i++)
            {
                if (!next[i].IsOptional)
                {
                    next[i] = next[i] with { IsOptional = true };
                    changed = true;
                }
            }
        }

        if (At("page") < 0)
        {
            Insert(At("panel") is >= 0 and var panel ? panel : next.Count, "page");
        }

        if (At("panel") < 0)
        {
            Insert(At("page") + 1, "panel");
        }

        var page = At("page");

        if (At("panel") < page)
        {
            throw new InvalidOperationException("The level list holds panels above pages.");
        }

        if (page == 0 || !UnitKeys.Contains(next[page - 1].Key))
        {
            var key = UnitKeys.FirstOrDefault(candidate => At(candidate) < 0)
                ?? throw new InvalidOperationException("The level list has no free key for the chapters.");
            Insert(page, key);
            page++;
        }

        var unit = next[page - 1].Key;
        MakeOptional(0, page - 1);
        MakeOptional(page + 1, At("panel"));

        return new Fitted(unit, next, changed);
    }
}

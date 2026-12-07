using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// Makes a Film's or Series' level list able to hold its legacy rows (#670, ADR 0074 amended). Every step only widens
/// what the rules allow (an inserted level is optional, a flag only turns optional), so no existing node is stranded.
/// Saved levels keep their id, key, label and order.
/// </summary>
public static class CinemaLegacyLevels
{
    /// <summary>The list that holds the legacy rows, and whether it had to change.</summary>
    public sealed record Fitted(IReadOnlyList<ProjectLevels.ResolvedLevel> Levels, bool Changed);

    /// <summary>The levels a legacy season and a legacy episode become.</summary>
    public static (string Outer, string Inner) Keys(ProjectKind kind) =>
        kind == ProjectKind.Series ? ("season", "episode") : ("sequence", "scene");

    /// <summary>Throws when no list that only widens can hold <paramref name="inner"/> under
    /// <paramref name="outer"/> at the root.</summary>
    public static Fitted Fit(Guid projectId, IReadOnlyList<ProjectLevels.ResolvedLevel> levels, string outer, string inner)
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

        if (At(outer) < 0)
        {
            Insert(At(inner) is >= 0 and var below ? below : 0, outer);
        }

        if (At(inner) < 0)
        {
            Insert(At(outer) + 1, inner);
        }

        if (At(inner) < At(outer))
        {
            // Putting them right would move the author's levels and could strand nodes.
            throw new InvalidOperationException($"The level list holds '{inner}' above '{outer}'.");
        }

        MakeOptional(0, At(outer));
        MakeOptional(At(outer) + 1, At(inner));

        return next.Count > StructureLimits.MaxLevels
            ? throw new InvalidOperationException($"The level list would pass {StructureLimits.MaxLevels} levels.")
            : new Fitted(next, changed);
    }
}

using LorEvolve.Api.Common;
using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// The 400s of a level save (#615), first failure answers. <see cref="Shape"/> needs no database and runs before the
/// transaction; <see cref="Against"/> checks the list against the project's current resolved levels inside it.
/// </summary>
internal static class ProjectLevelValidation
{
    public static IResult? Shape(ProjectLevelsRequest request)
    {
        if (request.Levels is not { Count: > 0 and <= StructureLimits.MaxLevels } levels)
        {
            return Problems.Field("levels", $"Give between 1 and {StructureLimits.MaxLevels} levels. To go back to the defaults, restore them.");
        }

        if (string.IsNullOrWhiteSpace(request.ExpectedVersion))
        {
            return Problems.Field("expectedVersion", "Send the version these levels were read at.");
        }

        var ids = new HashSet<Guid>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];

            if (level is null)
            {
                return Problems.Field($"levels[{i}]", "Give the level.");
            }

            if (level.Id is { } id && !ids.Add(id))
            {
                return Problems.Field($"levels[{i}].id", "This level is in the list twice.");
            }

            if (level.Id is null && level.Key is null)
            {
                return Problems.Field($"levels[{i}].key", "Give the new level a key.");
            }

            if (level.Key is { } key && !ProjectLevels.IsValidKey(key))
            {
                return Problems.Field($"levels[{i}].key", $"Use 1 to {StructureLimits.LevelMaxLength} lowercase letters, digits or hyphens.");
            }

            if (level.Key is { } listed && !keys.Add(listed))
            {
                return Problems.Field($"levels[{i}].key", "This key is in the list twice.");
            }

            if (level.Label?.Trim() is { Length: > StructureLimits.LevelLabelMaxLength })
            {
                return Problems.Field($"levels[{i}].label", $"Use at most {StructureLimits.LevelLabelMaxLength} characters.");
            }
        }

        return null;
    }

    /// <summary>The new ordered list, ids kept or assigned, or the 400 for the first item that does not fit.</summary>
    public static (List<ProjectLevels.ResolvedLevel>? Next, IResult? Refused) Against(
        IReadOnlyList<ProjectLevelInput> levels,
        IReadOnlyList<ProjectLevels.ResolvedLevel> current,
        IReadOnlySet<string> defaultKeys)
    {
        var byId = current.ToDictionary(level => level.Id);
        var next = new List<ProjectLevels.ResolvedLevel>(levels.Count);

        for (var i = 0; i < levels.Count; i++)
        {
            var input = levels[i];
            Guid id;
            string key;

            if (input.Id is { } given)
            {
                if (!byId.TryGetValue(given, out var existing))
                {
                    return (null, Problems.Field($"levels[{i}].id", "This level is not in this project."));
                }

                if (input.Key is not null && input.Key != existing.Key)
                {
                    return (null, Problems.Field($"levels[{i}].key", "A level's key cannot change. Rename it with its label."));
                }

                (id, key) = (given, existing.Key);
            }
            else
            {
                // A known key without its id would give the level a new id, or collide with the row it replaces.
                if (current.Any(level => level.Key == input.Key))
                {
                    return (null, Problems.Field($"levels[{i}].key", "This level already exists; send its id."));
                }

                (id, key) = (Guid.NewGuid(), input.Key!);
            }

            var label = string.IsNullOrWhiteSpace(input.Label) ? null : input.Label.Trim();

            // A level already saved without a name stays so: the legacy conversion inserts one (#666).
            if (label is null && !defaultKeys.Contains(key) && !(byId.TryGetValue(id, out var kept) && kept.Label is null))
            {
                return (null, Problems.Field($"levels[{i}].label", "Give this level a name."));
            }

            next.Add(new ProjectLevels.ResolvedLevel(id, key, label, input.IsOptional));
        }

        return (next, null);
    }

    /// <summary>A format's default level keys, the ones that need no label.</summary>
    public static IReadOnlySet<string> DefaultKeys(string? format) =>
        (ProjectStructures.DefaultLevels(format) ?? []).Select(level => level.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// A Writing story's list (#616): the built-ins first in their order, Arc the only one that may be left out, each
    /// with its built-in optional flag because the story tables encode it; every level after Beat is custom. Null when
    /// it fits, else the 400 for the first level that does not.
    /// </summary>
    public static IResult? Writing(IReadOnlyList<ProjectLevels.ResolvedLevel> next)
    {
        var builtIns = ProjectLevels.WritingDefaults(Guid.Empty);
        var at = 0;

        for (var i = 0; i < next.Count; i++)
        {
            var level = next[i];
            var builtIn = builtIns.FirstOrDefault(candidate => candidate.Key == level.Key);

            if (at < builtIns.Count)
            {
                // Arc may be skipped; Chapter, Scene and Beat may not.
                if (at == 0 && level.Key != "arc")
                {
                    at = 1;
                }

                if (level.Key != builtIns[at].Key)
                {
                    return Problems.Field($"levels[{i}].key", builtIn is null
                        ? "A custom level goes after Beat."
                        : $"Keep the story levels in their order: {builtIns[at].Key} comes here.");
                }

                if (level.IsOptional != builtIn!.IsOptional)
                {
                    return Problems.Field($"levels[{i}].isOptional", "A built-in story level keeps whether it can be skipped.");
                }

                at++;
            }
            else if (builtIn is not null)
            {
                return Problems.Field($"levels[{i}].key", "This story level is already in the list.");
            }
        }

        return at < builtIns.Count
            ? Problems.Field("levels", "A story keeps its Chapter, Scene and Beat levels.")
            : null;
    }
}

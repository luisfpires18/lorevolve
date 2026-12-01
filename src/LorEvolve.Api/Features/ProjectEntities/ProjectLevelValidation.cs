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
        string? format)
    {
        var byId = current.ToDictionary(level => level.Id);
        var defaultKeys = (ProjectStructures.DefaultLevels(format) ?? []).Select(level => level.Key).ToHashSet(StringComparer.Ordinal);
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

            if (label is null && !defaultKeys.Contains(key))
            {
                return (null, Problems.Field($"levels[{i}].label", "Give this level a name."));
            }

            next.Add(new ProjectLevels.ResolvedLevel(id, key, label, input.IsOptional));
        }

        return (next, null);
    }
}

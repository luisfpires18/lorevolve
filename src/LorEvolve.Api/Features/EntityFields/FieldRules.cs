namespace LorEvolve.Api.Features.EntityFields;

/// <summary>Field rules that lore and project entity types share and that do not depend on whose type it is.</summary>
internal static class FieldRules
{
    /// <summary>The choices a save stores: trimmed, blanks dropped, each once ignoring case, first spelling kept.</summary>
    internal static List<string> CleanOptions(IEnumerable<string?>? options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<string>();

        foreach (var raw in options ?? [])
        {
            var value = raw?.Trim();

            if (!string.IsNullOrWhiteSpace(value) && seen.Add(value))
            {
                kept.Add(value);
            }
        }

        return kept;
    }
}

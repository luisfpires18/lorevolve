using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The deleted-type part of a backup's content checks (version 62, #610).</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>
        /// Each tombstone names a type of this file, once, with its original name present and within the name bound; and no
        /// entry outside the Trash uses a tombstoned type, which the API never allows.
        /// </summary>
        private void RegisterTypeTombstones(
            IReadOnlyList<BackupEntityTypeTombstone> tombstones,
            IReadOnlyList<BackupEntity> entities,
            IReadOnlyList<BackupProjectEntity>? projectEntries)
        {
            var seen = new HashSet<Guid>();

            foreach (var tombstone in tombstones)
            {
                if (tombstone is null)
                {
                    Missing("a deleted type");
                    continue;
                }

                var what = $"The deleted type {Quote(tombstone.OriginalName ?? tombstone.EntityTypeId.ToString())}";
                Text(tombstone.OriginalName, LoreLimits.NameMaxLength, $"{what}'s name", required: true);

                if (!_types.ContainsKey(tombstone.EntityTypeId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} names a type this file does not hold.");
                }
                else if (!seen.Add(tombstone.EntityTypeId))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} is listed more than once.");
                }
            }

            var live = entities.Where(entry => entry is not null && entry.DeletedAt is null).Select(entry => entry.EntityTypeId)
                .Concat((projectEntries ?? []).Where(entry => entry is not null && entry.DeletedAt is null).Select(entry => entry.EntityTypeId));
            foreach (var typeId in live.Where(seen.Contains).Distinct())
            {
                Add(BackupIssueCodes.InvalidValue, $"An entry outside the Trash uses the deleted type {Quote(_types[typeId].Name)}.");
            }
        }
    }
}

using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Relationships;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.Timeline;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The relationship and timeline part of a backup's content checks.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        private void RegisterRelationshipTypes(IReadOnlyList<BackupRelationshipType> types)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var type in types)
            {
                if (type is null)
                {
                    Missing("a relation kind");
                    continue;
                }

                var what = $"The relation kind {Quote(type.Name)}";
                Register(type.Id, what);
                _relationshipTypes.Add(type.Id);

                if (Text(type.Name, RelationshipLimits.NameMaxLength, $"{what}'s name", required: true) && !names.Add(type.Name))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two relation kinds are both called {Quote(type.Name)}.");
                }

                Text(type.InverseName, RelationshipLimits.NameMaxLength, $"{what}'s other reading");
                Text(type.Description, RelationshipLimits.DescriptionMaxLength, $"{what}'s description");

                if (Defined(type.AgeOrder, $"{what}'s age rule") && type.IsSymmetric && type.AgeOrder != RelationshipAgeOrder.None)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} reads the same from both sides, so it cannot name an older side.");
                }

                if (Defined(type.FamilySemantic, $"{what}'s family meaning"))
                {
                    if (version < 18 && type.FamilySemantic == RelationshipFamilySemantic.NonStructuralFamily)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what}'s family meaning did not exist in format version {version}.");
                    }
                    else if (type.IsSymmetric && type.FamilySemantic.IsParent())
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} reads the same from both sides, so it cannot name a parent side.");
                    }
                }

                if (type.MinAgeDifferenceYears is < 0 || type.MaxAgeDifferenceYears is < 0)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a negative age gap.");
                }
                else if (type.MinAgeDifferenceYears > type.MaxAgeDifferenceYears)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what}'s smallest age gap is larger than its largest.");
                }
            }
        }

        private void CheckRelationship(BackupRelationship relationship)
        {
            if (relationship is null)
            {
                Missing("a relationship");
                return;
            }

            Register(relationship.Id, "A relationship");
            Defined(relationship.CanonStatus, "A relationship's Canon status");
            Text(relationship.Notes, RelationshipLimits.NotesMaxLength, "A relationship's notes");
            Reference(_relationshipTypes.Contains(relationship.RelationshipTypeId), "A relationship is of a relation kind the backup does not hold.");

            var source = _entities.GetValueOrDefault(relationship.SourceEntityId);
            var target = _entities.GetValueOrDefault(relationship.TargetEntityId);

            Reference(source is not null && target is not null, "A relationship connects an entry the backup does not hold.");

            if (relationship.SourceEntityId == relationship.TargetEntityId)
            {
                Add(BackupIssueCodes.InvalidValue, $"A relationship connects {(source is null ? "an entry" : Entry(source))} to itself.");
            }

            var periods = relationship.Periods ?? [];
            if (periods.Count > Relationships.RelationshipPeriods.MaxPeriods)
            {
                Add(BackupIssueCodes.InvalidValue, $"A relationship has more periods than LorEvolve keeps ({Relationships.RelationshipPeriods.MaxPeriods}).");
            }

            // Each period as a save allows it (Issue #18): an era of either end, or a dated span that does not end before it starts.
            foreach (var period in periods)
            {
                if (period is null)
                {
                    Missing("a period of a relationship");
                    continue;
                }

                if (period.EntityEraId is { } eraId)
                {
                    if (period.Start is not null || period.End is not null)
                    {
                        Add(BackupIssueCodes.InvalidValue, "A relationship's period is both dates and an era.");
                    }

                    Reference(
                        _eraOwner.TryGetValue(eraId, out var owner) && (owner == relationship.SourceEntityId || owner == relationship.TargetEntityId),
                        "A relationship's period names an era that is not one of its two entries'.");
                    continue;
                }

                if (period.Start is null && period.End is null)
                {
                    Add(BackupIssueCodes.InvalidValue, "A relationship's period has neither a start nor an end.");
                    continue;
                }

                if (period.Start is { } start)
                {
                    Point(start.EraId, start.Year, start.Month, start.MonthId, start.Day, "A relationship period's start");
                }

                if (period.End is { } end)
                {
                    Point(end.EraId, end.Year, end.Month, end.MonthId, end.Day, "A relationship period's end");
                }

                if (period.Start is { } from && period.End is { } to
                    && ChronologySpans.Lower(Value(from), Reckoning()) is { } lower
                    && ChronologySpans.Upper(Value(to), Reckoning()) is { } upper
                    && upper < lower)
                {
                    Add(BackupIssueCodes.InvalidValue, "A relationship's period ends before it starts.");
                }
            }
        }

        // ---------- Timeline ----------

        private void CheckTimelineEntry(BackupTimelineEntry entry)
        {
            if (entry is null)
            {
                Missing("a timeline entry");
                return;
            }

            var what = $"The moment {Quote(entry.Title)}";
            Register(entry.Id, what);
            Text(entry.Title, TimelineLimits.TitleMaxLength, $"{what}'s title", required: true);
            Text(entry.Description, TimelineLimits.DescriptionMaxLength, $"{what}'s description");
            Text(entry.EraLabel, TimelineLimits.EraLabelMaxLength, $"{what}'s year label");
            Defined(entry.CanonStatus, $"{what}'s Canon status");
            Defined(entry.DateKind, $"{what}'s kind of date");
            Point(entry.StartEraId, entry.StartYear, entry.StartMonth, entry.StartMonthId, entry.StartDay, $"{what}'s start");
            Point(entry.EndEraId, entry.EndYear, entry.EndMonth, entry.EndMonthId, entry.EndDay, $"{what}'s end");

            var participants = new HashSet<Guid>();
            foreach (var participant in Required(entry.ParticipantEntityIds, $"{what}'s participants"))
            {
                Reference(_entities.ContainsKey(participant), $"{what} names a participant the backup does not hold.");

                if (!participants.Add(participant))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} names the same participant twice.");
                }
            }

            if (entry.StoryIds is { } storyIds)
            {
                if (version < 21)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is linked to stories, which a backup this old cannot say. It was not written by LorEvolve.");
                }

                var linked = new HashSet<Guid>();
                foreach (var story in storyIds)
                {
                    Reference(_stories.Contains(story), $"{what} is linked to a story the backup does not hold.");

                    if (!linked.Add(story))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} is linked to the same story twice.");
                    }
                }
            }

            if (entry.Validation is { } details)
            {
                Term(details.EventKindTermId, ValidationTermKind.EventKind, $"{what} is described with an event kind the backup does not hold.");
                Term(details.MethodTermId, ValidationTermKind.Method, $"{what} is described with a method the backup does not hold.");

                if (details.ParticipantEntityId is { } participant)
                {
                    Reference(_entities.ContainsKey(participant), $"{what} is described with a participant the backup does not hold.");
                }
            }
        }

        // ---------- Stories ----------
    }
}

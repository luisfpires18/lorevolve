namespace LorEvolve.Api.Features.Export;

/// <summary>
/// A custom calendar (since version 22): its months in the order of the year. Ids are preserved because dates name the
/// months; nothing derived - a rank, a formatted date - is carried.
/// </summary>
public sealed record BackupChronologyCalendar(Guid Id, IReadOnlyList<BackupChronologyCalendarMonth> Months);

/// <summary>One month: <paramref name="SortOrder"/> is its place in the year from 0, <paramref name="DayCount"/> its length.</summary>
public sealed record BackupChronologyCalendarMonth(
    Guid Id,
    string Name,
    string? Abbreviation,
    int SortOrder,
    int DayCount);

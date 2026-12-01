using LorEvolve.Api.Data;
using LorEvolve.Api.Features.FamilyTrees;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Lore;

/// <summary>What a Lore list read is filtered by: the same values the list and the ids read both bind from the query string.</summary>
internal sealed record EntityListCriteria(
    string? Search,
    Guid? EntityTypeId,
    Guid? EntityTypeGroupId,
    CanonStatus? CanonStatus,
    string? Tag,
    bool IncludeArchived,
    bool FamilyTreeEligible,
    bool IncludeDescendants,
    string[]? Field,
    bool Exact,
    bool NamesOnly);

/// <summary>
/// <paramref name="Refused"/> is a field filter that did not resolve; <paramref name="NoMatch"/> is a search with no letter
/// or digit in it, which matches nothing. Otherwise <paramref name="Query"/> is the filtered entries and, when words were
/// searched, <paramref name="Matches"/> and <paramref name="Expression"/> say which the index holds.
/// </summary>
internal sealed record EntityListFilterResult(
    IQueryable<LoreEntity> Query,
    IQueryable<EntitySearchMatch>? Matches,
    string? Expression,
    IResult? Refused,
    bool NoMatch);

/// <summary>
/// The one place that decides which entries a Lore list matches, so the list a page is read from and the ids Select all
/// reads cannot drift apart: search, type and branch, group, canon status, tag, field filters, archived.
/// </summary>
internal static class EntityListFilter
{
    internal static async Task<EntityListFilterResult> ApplyAsync(
        LorEvolveDbContext db,
        Guid universeId,
        EntityListCriteria criteria,
        CancellationToken cancellationToken)
    {
        var (search, entityTypeId, entityTypeGroupId, canonStatus, tag, includeArchived, familyTreeEligible, includeDescendants, field, exact, namesOnly) = criteria;

        // Custom-field filters, all checked before anything is read: one that does not resolve is refused, never dropped.
        var (fieldFilters, fieldErrors) = await EntityFieldFilters.ResolveAsync(
            db, universeId, entityTypeId, field ?? [], cancellationToken);
        if (fieldErrors is not null)
        {
            return new EntityListFilterResult(db.Entities.Where(_ => false), null, null, Results.ValidationProblem(fieldErrors), false);
        }

        // The Trash is not a filter on this listing, it is outside it. An entry the author
        // threw away must not come back through browse, search, a tag or a picker, and
        // includeArchived deliberately does not reach it: archiving and trashing are
        // different statements about an entry.
        var query = db.Entities.AsNoTracking()
            .Where(entity => entity.UniverseId == universeId && entity.DeletedAt == null);

        if (!includeArchived)
        {
            query = query.Where(entity => !entity.IsArchived);
        }

        // Exact by default, as every caller has always had it. Lore's browser asks for the branch: the type and every type
        // nested beneath it at any depth, worked out here from the universe's small type graph rather than sent as a list.
        if (entityTypeId is { } typeId && includeDescendants)
        {
            var parentOf = await db.EntityTypes.AsNoTracking()
                .Where(type => type.UniverseId == universeId)
                .ToDictionaryAsync(type => type.Id, type => type.ParentId, cancellationToken);
            var branch = EntityTypeHierarchy.Branch(parentOf, typeId).ToList();
            query = query.Where(entity => branch.Contains(entity.EntityTypeId));
        }
        else if (entityTypeId is { } exactTypeId)
        {
            query = query.Where(entity => entity.EntityTypeId == exactTypeId);
        }

        // A semantic group (Issue #36): entries of every type in it, by its membership as it is now. The membership row is
        // matched by the group's id and the entry's type, both indexed; a group of another universe can only name that
        // universe's types, which this universe's entries never have - an empty page, like a foreign type id.
        if (entityTypeGroupId is { } groupId)
        {
            query = query.Where(entity => db.EntityTypeGroupMembers.Any(member =>
                member.EntityTypeGroupId == groupId && member.EntityTypeId == entity.EntityTypeId));
        }

        if (canonStatus is { } status)
        {
            query = query.Where(entity => entity.CanonStatus == status);
        }

        // Before the count, the order and the page, like every other condition here (ADR 0007 amendment, 034).
        query = EntityFieldFilters.Apply(query, fieldFilters);

        // The Family Tree's pickers: only entries whose type the author made eligible - itself or through a group enabled for
        // the tree - never by what the type or group is called.
        if (familyTreeEligible)
        {
            var eligible = FamilyTreeEligibility.TypeIds(db, universeId);
            query = query.Where(entity => eligible.Contains(entity.EntityTypeId));
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            var slug = tag.Trim().ToLowerInvariant();
            query = query.Where(entity => entity.EntityTags.Any(link => link.Tag!.Slug == slug));
        }

        // Full text, over the name, the aliases, the summary and the article the author wrote -
        // never over the Tiptap JSON that carries it. The index answers only "which entries hold
        // these words"; every other question this listing asks - ownership, the Trash, archiving,
        // the type, the tag - is still answered by the columns below, so the index cannot
        // disagree with them about what is visible.
        IQueryable<EntitySearchMatch>? matches = null;
        string? expression = null;

        // Exact: only the entry called what was typed, by its name or one of its aliases, whole and ignoring case - never one
        // that merely mentions it. A filter like the others, so it is ordered like browsing.
        if (exact && !string.IsNullOrWhiteSpace(search))
        {
            var wanted = search.Trim().ToLower();
            query = query.Where(entity => entity.Name.ToLower() == wanted || entity.Aliases.Any(alias => alias.Value.ToLower() == wanted));
        }
        else if (!string.IsNullOrWhiteSpace(search))
        {
            // Names only: a picker chooses an entry by what it is called, so one that merely mentions the words is not offered.
            expression = EntitySearchIndex.BuildMatchExpression(search, namesOnly);

            // Something was typed, but not a single letter or digit in it. Nothing can match a
            // search for "%" and nothing did before either, so this is an empty page rather
            // than an unfiltered one - dropping the filter would answer a search with the whole
            // universe.
            if (expression is null)
            {
                return new EntityListFilterResult(query, null, null, null, true);
            }

            matches = EntitySearchIndex.Match(db, expression);
        }

        return new EntityListFilterResult(query, matches, expression, null, false);
    }
}

using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Features.Lore.EntityTypeEndpoints;

namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// The rules for a type's field definitions - adding, editing and archiving a field, and what refuses each - and for moving a
/// type out from under links to it. Split from <see cref="EntityTypeEndpoints"/>, which maps the routes and calls these, so an
/// AI change's checks and commit and the Trash restore reuse the very same rules (ADR 0062).
/// </summary>
internal static class EntityTypeFields
{
    /// <summary>
    /// The refusal for moving the type <paramref name="typeId"/> beneath <paramref name="newParentId"/> (null for the root)
    /// while a link field limited to a type the move takes it out from under links to an entry of it or of a type nested
    /// beneath it (Issue #61) - or null. Such a link would no longer fit, and nothing is cleared to make it: the author changes
    /// the links first, as for leaving a group. The branch moves whole, so only the types above it that it leaves matter. Links
    /// from the Trash and from eras count. Read-only; <paramref name="parentOf"/> is the graph before the move. Shared with an
    /// AI change's checks.
    /// </summary>
    internal static async Task<IResult?> LeavingBranchRefusalAsync(
        LorEvolveDbContext db,
        IReadOnlyDictionary<Guid, Guid?> parentOf,
        Guid typeId,
        string typeName,
        Guid? newParentId,
        CancellationToken cancellationToken)
    {
        var left = parentOf.GetValueOrDefault(typeId) is { } oldParent ? EntityTypeHierarchy.Lineage(parentOf, oldParent) : [];
        if (newParentId is { } newParent)
        {
            left.ExceptWith(EntityTypeHierarchy.Lineage(parentOf, newParent));
        }

        if (left.Count == 0)
        {
            return null;
        }

        var leaving = left.ToList();
        var moving = EntityTypeHierarchy.Branch(parentOf, typeId).ToList();
        var relying = await db.EntityFieldDefinitions.AsNoTracking()
            .Where(field => field.TargetEntityTypeId != null && leaving.Contains(field.TargetEntityTypeId.Value))
            .Select(field => new
            {
                field.Name,
                TypeName = field.EntityType!.Name,
                TargetName = field.TargetEntityType!.Name,
                Archived = field.ArchivedAt != null,
                Links = field.Values.Count(value => value.ReferencedEntityId != null && moving.Contains(value.ReferencedEntity!.EntityTypeId))
                    + db.EntityEraFieldValues.Count(value => value.FieldDefinitionId == field.Id
                        && value.ReferencedEntityId != null
                        && moving.Contains(value.ReferencedEntity!.EntityTypeId)),
            })
            .Where(field => field.Links > 0)
            .ToListAsync(cancellationToken);

        if (relying.Count == 0)
        {
            return null;
        }

        var ordered = relying.OrderBy(field => field.TypeName, StringComparer.Ordinal).ThenBy(field => field.Name, StringComparer.Ordinal).ToList();
        var first = ordered[0];
        var others = ordered.Count - 1;
        var links = first.Links == 1 ? "1 link" : $"{first.Links} links";

        return Results.Problem(
            title: "Type is in use",
            detail: $"{typeName} can't move out from under {first.TargetName} because the field \"{first.Name}\"{ArchivedMark(first.Archived)} on {first.TypeName} "
                + $"is limited to {first.TargetName} and has {links} to {typeName} entries or entries of a type nested beneath it"
                + (others == 0 ? string.Empty : others == 1 ? ", and 1 other field does too" : $", and {others} other fields do too")
                + ". Change those links first, then try again.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = BranchInUseCode });
    }

    /// <summary>
    /// Adding a field after the caller's access check: the route's, and an approved AI change's (ADR 0062), inside the
    /// approval's transaction. Answers the type.
    /// </summary>
    internal static async Task<IResult> AddFieldCoreAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid typeId,
        FieldDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        var entityType = await FindTypeAsync(db, universeId, typeId, cancellationToken);
        if (entityType is null)
        {
            return Results.NotFound();
        }

        if (LoreValidation.ValidateField(request) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        // One writer at a time from here (IMMEDIATE), so the target checked below cannot be deleted before the field that
        // names it is written: a type or group delete racing this one either sees the field or is seen as gone.
        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        if (await FieldAddRefusalAsync(db, universeId, typeId, request, cancellationToken) is { } refused)
        {
            return refused;
        }

        var name = request.Name!.Trim();

        var order = request.DisplayOrder
            ?? await db.EntityFieldDefinitions.Where(field => field.EntityTypeId == typeId)
                .Select(field => (int?)field.DisplayOrder).MaxAsync(cancellationToken) + 1
            ?? 1;

        var definition = new EntityFieldDefinition
        {
            Id = Guid.NewGuid(),
            EntityTypeId = typeId,
            Name = name,
            Kind = request.Kind,
            Semantic = request.Semantic,
            IsRequired = request.IsRequired,
            DisplayOrder = order,
            DefaultValue = LoreValidation.Normalize(request.DefaultValue),
            TargetEntityTypeId = request.TargetEntityTypeId,
            TargetGroupId = request.TargetGroupId,
            ImageShape = request.Kind == EntityFieldKind.Image ? request.ImageShape ?? FieldImageShape.Free : null,
        };

        AddOptions(definition, request.Options);

        db.EntityFieldDefinitions.Add(definition);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException failure) when (DatabaseFailures.IsUniqueViolation(failure))
        {
            return FieldNameTaken(archived: false);
        }

        await transaction.CommitAsync(cancellationToken);

        var types = await LoadTypesAsync(db, universeId, cancellationToken);
        return Results.Ok(types.First(type => type.Id == typeId));
    }

    /// <summary>
    /// What refuses a new field once its shape is valid: a target that is not this universe's, a name the type's fields already
    /// use (archived ones included), a meaning another field holds. Read-only, so an AI change's check (ADR 0062) asks the same
    /// before anything is approved; the add itself asks again inside its transaction.
    /// </summary>
    internal static async Task<IResult?> FieldAddRefusalAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid typeId,
        FieldDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        if (await UnknownTargetAsync(db, universeId, request.TargetEntityTypeId, cancellationToken))
        {
            return UnknownTarget();
        }

        if (await UnknownGroupAsync(db, universeId, request.TargetGroupId, cancellationToken))
        {
            return UnknownGroup();
        }

        if (await NameClashAsync(db, typeId, null, request.Name!.Trim(), cancellationToken) is { } nameClash)
        {
            return FieldNameTaken(nameClash);
        }

        if (await SemanticClashAsync(db, typeId, null, request.Semantic, cancellationToken) is { } semanticClash)
        {
            return SemanticTaken(request.Semantic!.Value, semanticClash);
        }

        return null;
    }

    internal static async Task<IResult> UpdateFieldCoreAsync(
        Guid universeId,
        Guid typeId,
        Guid fieldId,
        FieldDefinitionRequest request,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var definition = await db.EntityFieldDefinitions
            .Include(field => field.Options)
            .FirstOrDefaultAsync(field => field.Id == fieldId && field.EntityTypeId == typeId, cancellationToken);

        if (definition is null)
        {
            return Results.NotFound();
        }

        // An archived field is kept exactly as it was archived, so its restore checks what was there. Editing it would be
        // editing something no form shows (Issue #39).
        if (definition.ArchivedAt is not null)
        {
            return Results.Problem(
                title: "Field is archived",
                detail: $"\"{definition.Name}\" is archived. Restore it before changing its settings.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = FieldArchivedCode });
        }

        // Read inside the gate's transaction, so nothing can land between this comparison and the write. A missing version is
        // refused like an old one: an edit that cannot say what it was made over is never trusted to be current (ADR 0043).
        if (!EditVersion.Matches(definition.Version, request.ExpectedVersion))
        {
            return FieldChanged(definition.Version);
        }

        if (await FieldEditRefusalAsync(db, universeId, typeId, definition, request, cancellationToken) is { } refused)
        {
            return refused;
        }

        definition.Name = request.Name!.Trim();
        definition.TargetEntityTypeId = request.TargetEntityTypeId;
        definition.TargetGroupId = request.TargetGroupId;
        definition.Kind = request.Kind;

        // A new shape keeps the stored pictures as they are; the next crop uses it (Issue #238).
        definition.ImageShape = request.Kind == EntityFieldKind.Image
            ? request.ImageShape ?? definition.ImageShape ?? FieldImageShape.Free
            : null;

        // Meaning is metadata about the field, not about what is stored in it, so it may be
        // declared or withdrawn at any time - unlike the kind, which is frozen once values exist.
        definition.Semantic = request.Semantic;
        definition.IsRequired = request.IsRequired;
        // An edit keeps the field's place, whatever it sends: the order is the type's layout's (Issue #26), saved under its own
        // version, so a drawer opened before a reorder can never put the field back where it was.
        definition.DefaultValue = LoreValidation.Normalize(request.DefaultValue);

        if (request.Options is not null)
        {
            var keep = KeptOptions(request.Options);

            // Every choice left out was found unused, now and in older versions, by the refusal above.
            foreach (var option in definition.Options.Where(option => !keep.Contains(option.Value)).ToList())
            {
                definition.Options.Remove(option);
            }

            var existing = new HashSet<string>(
                definition.Options.Select(option => option.Value),
                StringComparer.OrdinalIgnoreCase);

            var order = 0;
            foreach (var value in keep)
            {
                order++;
                if (existing.Contains(value))
                {
                    continue;
                }

                // Added through the set, not the tracked collection: a new option arrives with its id already set, and EF
                // Core would take one found in the collection that way for an existing row and update nothing.
                db.EntityFieldOptions.Add(new EntityFieldOption
                {
                    Id = Guid.NewGuid(),
                    FieldDefinitionId = fieldId,
                    Value = value,
                    DisplayOrder = order,
                });
            }
        }

        // An edit that changed something moves the version on, exactly once; an unchanged save leaves every other open
        // drawer current.
        if (db.ChangeTracker.HasChanges())
        {
            definition.Version++;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException failure) when (DatabaseFailures.IsUniqueViolation(failure))
        {
            return FieldNameTaken(archived: false);
        }

        var types = await LoadTypesAsync(db, universeId, cancellationToken);
        return Results.Ok(types.First(type => type.Id == typeId));
    }

    private static HashSet<string> KeptOptions(IReadOnlyList<string> options) => new(
        options.Where(option => !string.IsNullOrWhiteSpace(option)).Select(option => option.Trim()),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What refuses an edit of an active field, its version aside: its shape, a kind change over values it holds now or in an
    /// older version, a name or meaning another field holds, a target not of this universe or narrower than its links, required
    /// while entries or eras leave it empty, a choice left out that an entry or an older version still uses. Read-only, so an AI
    /// change's check (ADR 0062) asks exactly what the edit will; the edit asks again inside its transaction.
    /// </summary>
    internal static async Task<IResult?> FieldEditRefusalAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid typeId,
        EntityFieldDefinition definition,
        FieldDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        var fieldId = definition.Id;

        if (LoreValidation.ValidateField(request) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        // An era's override is a value of the field too (Issue #41).
        var hasValues = await db.EntityFieldValues.AnyAsync(value => value.FieldDefinitionId == fieldId, cancellationToken)
            || await db.EntityEraFieldValues.AnyAsync(value => value.FieldDefinitionId == fieldId, cancellationToken)
            || await db.EntityFieldImages.AnyAsync(image => image.FieldDefinitionId == fieldId, cancellationToken)
            || await db.EntityFieldAudios.AnyAsync(audio => audio.FieldDefinitionId == fieldId, cancellationToken);

        // Changing the kind would reinterpret every stored value, so it is refused while
        // any exist. Renaming and reordering stay safe. An older version's values count too: restoring
        // that version would otherwise write a value of the old kind into a field of the new one, or
        // nothing at all (Issue #39). Read inside the gate's transaction, like every check here.
        if (definition.Kind != request.Kind)
        {
            if (hasValues)
            {
                return Results.Problem(
                    title: "Field is in use",
                    detail: "This field already holds values, so its type cannot change. "
                        + "Add a new field instead.",
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = KindLockedCode });
            }

            if (await db.EntityRevisionFieldValues.AnyAsync(value => value.FieldDefinitionId == fieldId, cancellationToken)
                || await InProgressionHistoryAsync(db, fieldId, cancellationToken))
            {
                return Results.Problem(
                    title: "Field is in older versions",
                    detail: "Older versions of entries recorded values in this field, so its type cannot change. "
                        + "Add a new field instead.",
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = KindLockedCode });
            }
        }

        var name = request.Name!.Trim();

        if (!string.Equals(definition.Name, name, StringComparison.Ordinal)
            && await NameClashAsync(db, typeId, fieldId, name, cancellationToken) is { } nameClash)
        {
            return FieldNameTaken(nameClash);
        }

        if (await SemanticClashAsync(db, typeId, fieldId, request.Semantic, cancellationToken) is { } semanticClash)
        {
            return SemanticTaken(request.Semantic!.Value, semanticClash);
        }

        if (await UnknownTargetAsync(db, universeId, request.TargetEntityTypeId, cancellationToken))
        {
            return UnknownTarget();
        }

        if (await UnknownGroupAsync(db, universeId, request.TargetGroupId, cancellationToken))
        {
            return UnknownGroup();
        }

        // Narrowing a link field - from any type to one, from one type to another, or to a group - is refused while any entry
        // links it to an entry the new limit would not allow: nothing is cleared or rewritten behind the author's back.
        // Widening to any type is always safe.
        if (((request.TargetEntityTypeId is { } target && target != definition.TargetEntityTypeId)
                || (request.TargetGroupId is { } group && group != definition.TargetGroupId))
            && await TargetConflictAsync(db, universeId, fieldId, request.TargetEntityTypeId, request.TargetGroupId, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        // Making a field required is refused while a live entry of the type has no value for it: the next save of each would
        // fail, so the author fills them in first. An entry in the Trash is not checked until it is back and saved again.
        if (request.IsRequired && !definition.IsRequired
            && await MissingRequiredAsync(db, typeId, fieldId, cancellationToken) is > 0 and var missing)
        {
            return RequiredMissing(definition.Name, await TypeNameAsync(db, typeId, cancellationToken), missing, restoring: false);
        }

        // An era may leave an optional field empty; a required one it may not (Issue #41), so the author changes those first.
        if (request.IsRequired && !definition.IsRequired
            && await db.EntityEraFieldValues.AnyAsync(value => value.FieldDefinitionId == fieldId && value.IsCleared, cancellationToken))
        {
            return Results.Problem(
                title: "Field can't be required yet",
                detail: $"Some entries' eras leave {definition.Name} empty, so it can't be required. "
                    + "Give it a value in those eras, or let them inherit it, first.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = RequiredClearedCode });
        }

        if (request.Options is not null)
        {
            var keep = KeptOptions(request.Options);

            // An option still chosen somewhere is kept, so removing it cannot quietly drop
            // an author's answer.
            foreach (var option in definition.Options.Where(option => !keep.Contains(option.Value)))
            {
                var optionInUse = await db.EntityFieldValues.AnyAsync(value => value.OptionId == option.Id, cancellationToken)
                    || await db.EntityEraFieldValues.AnyAsync(value => value.OptionId == option.Id, cancellationToken);

                if (optionInUse)
                {
                    return Results.Problem(
                        title: "Option is in use",
                        detail: $"The option \"{option.Value}\" is chosen on at least one entity. "
                            + "Clear it there before removing the option.",
                        statusCode: StatusCodes.Status409Conflict,
                        extensions: new Dictionary<string, object?> { ["code"] = OptionInUseCode });
                }

                // An older version that chose it could no longer be restored as it was written, so the choice stays.
                if (await db.EntityRevisionFieldValues.AnyAsync(value => value.OptionId == option.Id, cancellationToken)
                    || await InProgressionHistoryAsync(db, option.Id, cancellationToken))
                {
                    return Results.Problem(
                        title: "Option is in an older version",
                        detail: $"The option \"{option.Value}\" is recorded in an older version of an entry. "
                            + "Keep it, so that version can still be restored.",
                        statusCode: StatusCodes.Status409Conflict,
                        extensions: new Dictionary<string, object?> { ["code"] = OptionInHistoryCode });
                }
            }
        }

        return null;
    }

    /// <summary>The 409 for a field edit made over a version that is no longer current.</summary>
    private static IResult FieldChanged(int currentVersion) =>
        EditVersion.Changed(
            FieldChangedCode,
            "Field changed",
            "This field was changed after it was opened here. Nothing was saved.",
            currentVersion);

    private static Task<bool> InProgressionHistoryAsync(LorEvolveDbContext db, Guid id, CancellationToken cancellationToken) =>
        ProgressionHistory(db, id).AnyAsync(cancellationToken);

    /// <summary>
    /// The archive itself, inside the caller's transaction: the route's reconciliation, or an approved AI change's gate
    /// (ADR 0062). Archiving only takes facts away from the rules, so the gate can never refuse it.
    /// </summary>
    internal static async Task<IResult> ArchiveFieldCoreAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid typeId,
        Guid fieldId,
        CancellationToken cancellationToken)
    {
        var definition = await db.EntityFieldDefinitions
            .FirstOrDefaultAsync(field => field.Id == fieldId && field.EntityTypeId == typeId && field.EntityType!.UniverseId == universeId, cancellationToken);

        if (definition is null)
        {
            return Results.NotFound();
        }

        if (definition.ArchivedAt is null)
        {
            definition.ArchivedAt = DateTime.UtcNow;
            definition.Version++;
            await db.SaveChangesAsync(cancellationToken);
            await InvalidateOpenFormsAsync(db, fieldId, cancellationToken);
        }

        var types = await LoadTypesAsync(db, universeId, cancellationToken);
        return Results.Ok(types.First(type => type.Id == typeId));
    }

    private static Task<string> TypeNameAsync(LorEvolveDbContext db, Guid typeId, CancellationToken cancellationToken) =>
        db.EntityTypes.Where(type => type.Id == typeId).Select(type => type.Name).SingleAsync(cancellationToken);

    private static void AddOptions(EntityFieldDefinition definition, IReadOnlyList<string>? options)
    {
        if (options is null)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = 0;

        foreach (var raw in options)
        {
            var value = raw?.Trim();
            if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
            {
                continue;
            }

            order++;
            definition.Options.Add(new EntityFieldOption
            {
                Id = Guid.NewGuid(),
                FieldDefinitionId = definition.Id,
                Value = value,
                DisplayOrder = order,
            });
        }
    }

    /// <summary>
    /// Whether some other field on this type already claims that meaning - null when none does, else whether that field is
    /// archived. Checked here so the author gets a readable error rather than a unique-index violation, and enforced again by
    /// the index so a race cannot leave a rule with two birth years to choose from. An archived field keeps its meaning, so it
    /// still holds it (Issue #39): restoring it can then never meet a second birth year.
    /// </summary>
    private static async Task<bool?> SemanticClashAsync(
        LorEvolveDbContext db,
        Guid typeId,
        Guid? excludingFieldId,
        EntityFieldSemantic? semantic,
        CancellationToken cancellationToken)
    {
        if (semantic is not { } value)
        {
            return null;
        }

        var chain = await InheritanceChainAsync(db, typeId, cancellationToken);
        return await db.EntityFieldDefinitions
            .Where(field => chain.Contains(field.EntityTypeId) && field.Semantic == value && field.Id != excludingFieldId)
            .Select(field => (bool?)(field.ArchivedAt != null))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static IResult SemanticTaken(EntityFieldSemantic semantic, bool archived) =>
        Problems.Field(
            "semantic",
            archived
                ? $"An archived field on this type, or a type above or inside it, is already {LoreValidation.SemanticWord(semantic)}. "
                    + "Only one field may mean it. Restore that field, or choose no meaning here."
                : $"Another field on this type, or a type above or inside it, is already {LoreValidation.SemanticWord(semantic)}. "
                    + "Only one field may mean it.");

    /// <summary>
    /// Whether another field on this type already has the name - null when none does, else whether that field is archived. An
    /// archived field keeps its name, so a restore can never meet a twin.
    /// </summary>
    private static async Task<bool?> NameClashAsync(
        LorEvolveDbContext db,
        Guid typeId,
        Guid? excludingFieldId,
        string name,
        CancellationToken cancellationToken)
    {
        var chain = await InheritanceChainAsync(db, typeId, cancellationToken);
        return await db.EntityFieldDefinitions
            .Where(field => chain.Contains(field.EntityTypeId) && field.Name == name && field.Id != excludingFieldId)
            .Select(field => (bool?)(field.ArchivedAt != null))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static IResult FieldNameTaken(bool archived) =>
        Problems.Field(
            "name",
            archived
                ? "An archived field on this type, or a type above or inside it, already has that name. Restore it, or choose another name."
                : "This type, or a type above or inside it, already has a field with that name.");

    /// <summary>
    /// Whether a link field names a type that is not this universe's. One answer for a type that does not exist and one
    /// that belongs to another universe, so neither can be told apart.
    /// </summary>
    private static async Task<bool> UnknownTargetAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid? target,
        CancellationToken cancellationToken) =>
        target is { } typeId
        && !await db.EntityTypes.AnyAsync(type => type.Id == typeId && type.UniverseId == universeId, cancellationToken);

    /// <summary>Whether a link field names a group that is not this universe's; the same answer for missing and foreign.</summary>
    private static async Task<bool> UnknownGroupAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid? target,
        CancellationToken cancellationToken) =>
        target is { } groupId
        && !await db.EntityTypeGroups.AnyAsync(group => group.Id == groupId && group.UniverseId == universeId, cancellationToken);

    private static IResult UnknownGroup() =>
        Problems.Field("targetGroupId", "Choose a group from this universe, or any Lore type.");

    private static IResult UnknownTarget() =>
        Problems.Field("targetEntityTypeId", "Choose a type from this universe, or any Lore type.");
}

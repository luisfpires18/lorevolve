using LorEvolve.Api.Features.Lore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>A new node: its level, the node it sits under (null for a root), and where among its siblings. A Writing
/// story's root names the beat it sits under (#616); a project's node never has one.</summary>
public sealed record ProjectNodeRequest(
    string? Level,
    Guid? ParentId = null,
    string? Title = null,
    string? Summary = null,
    string? Body = null,
    int? Place = null,
    Guid? BeatId = null);

/// <summary>A node save. The four script fields belong to a panel only (#295); null leaves them empty. A null
/// <paramref name="CanonStatus"/> keeps the node's status (#598), so saves without a picker never reset it. Like the
/// text, <paramref name="CanonEntityId"/> is replaced (#665): null clears the lore link.</summary>
public sealed record ProjectNodeUpdate(
    string? Title,
    string? Summary,
    string? Body,
    int? ExpectedVersion = null,
    string? Dialogue = null,
    string? Caption = null,
    string? Sfx = null,
    string? Notes = null,
    CanonStatus? CanonStatus = null,
    Guid? CanonEntityId = null);

/// <summary>Where a node goes: its parent (null = root) and its place there, clamped to the list. A Writing story's
/// root move may name another beat (#616); without one it stays on its beat.</summary>
public sealed record ProjectNodeMove(int Place, Guid? ParentId = null, Guid? BeatId = null);

/// <summary>A node in the tree read: everything but its body, whose size is given instead.</summary>
public sealed record ProjectNodeSummary(
    Guid Id,
    Guid? ParentId,
    string Level,
    string? Title,
    string? Summary,
    int BodyLength,
    int SortOrder,
    int Version,
    CanonStatus CanonStatus,
    FieldImageRef? Image = null,
    Guid? BeatId = null);

/// <summary>One node in full. <see cref="FieldImageRef.FieldId"/> of <paramref name="Image"/> is the node id (#295).
/// <paramref name="CanonEntityName"/> is null when the linked lore entry is no longer live (#665).</summary>
public sealed record ProjectNodeDetail(
    Guid Id,
    Guid? ParentId,
    string Level,
    string? Title,
    string? Summary,
    string? Body,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int Version,
    CanonStatus CanonStatus,
    string? Dialogue = null,
    string? Caption = null,
    string? Sfx = null,
    string? Notes = null,
    FieldImageRef? Image = null,
    Guid? BeatId = null,
    Guid? CanonEntityId = null,
    string? CanonEntityName = null);

/// <summary>The whole structure with the rules that shape it, so a client never holds its own copy of them.</summary>
public sealed record ProjectStructureTree(
    string? Format,
    string[] Roots,
    IReadOnlyDictionary<string, string[]> Children,
    IReadOnlyList<ProjectNodeSummary> Nodes,
    IReadOnlyList<ProjectLevelSummary> Levels);

/// <summary>One level of a project's structure (#614): a stable id, the key nodes hold, the author's label (null for the
/// built-in word), whether a parent may skip it, and its place, 0 at the top.</summary>
public sealed record ProjectLevelSummary(Guid Id, string Key, string? Label, bool IsOptional, int Order);

/// <summary>One level in a level save (#615). No id: a new custom level whose key the client chooses. An omitted key
/// keeps the level's key; keys never change. An empty label means the built-in word.</summary>
public sealed record ProjectLevelInput(Guid? Id, string? Key, string? Label, bool IsOptional);

/// <summary>The whole ordered level list of a project, saved over <see cref="ProjectLevelsResponse.Version"/>.</summary>
public sealed record ProjectLevelsRequest(IReadOnlyList<ProjectLevelInput>? Levels, string? ExpectedVersion);

/// <summary>A project's levels (#615). <paramref name="IsDefault"/>: none saved. <paramref name="IsEditable"/>: a
/// property of the resource, the same for every caller; a Writing story's levels are editable since #616.</summary>
public sealed record ProjectLevelsResponse(
    Guid ProjectId,
    IReadOnlyList<ProjectLevelSummary> Levels,
    string Version,
    bool IsDefault,
    bool IsEditable);

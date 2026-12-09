using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// One unit of a project's authored structure (#290): an act, a sequence, a scene, a beat, and later the season,
/// episode, segment, shot, issue, chapter, page and panel levels other formats add.
///
/// <para>One self-referencing table for every format rather than a table per level. Which level may sit where is not
/// held here but in <see cref="ProjectStructures"/>, keyed by the project's format, so a new format is a rule entry
/// and never a new hierarchy. The older season, episode, page and panel tables stay for older Film and Series
/// rows and older backups; a Comic's rows are converted into nodes (<see cref="ComicLegacyConversion"/>, #666).</para>
/// </summary>
public sealed class ProjectNode
{
    public Guid Id { get; set; }

    /// <summary>The owning project, or null for a node a Writing story owns (#616); exactly one owner is set.</summary>
    public Guid? ProjectId { get; set; }

    public CreativeProject? Project { get; set; }

    /// <summary>The owning Writing story (#616), for a node of a custom level below Beat.</summary>
    public Guid? StoryId { get; set; }

    public Stories.Story? Story { get; set; }

    /// <summary>The beat a story node sits under (#616), set exactly when <see cref="StoryId"/> is. Every node of one
    /// subtree carries its root's beat, so Trash, isolation and the beat's erase work in one predicate.</summary>
    public Guid? BeatId { get; set; }

    public Stories.SceneBeat? Beat { get; set; }

    /// <summary>The node it sits under, or null for a root of the project's structure (directly under its beat for a
    /// story node).</summary>
    public Guid? ParentId { get; set; }

    public ProjectNode? Parent { get; set; }

    public List<ProjectNode> Children { get; set; } = [];

    /// <summary>The level word, one of <see cref="ProjectStructures"/>' levels: "act", "scene", "beat".</summary>
    public required string Level { get; set; }

    /// <summary>Optional: a beat or a shot is often untitled.</summary>
    public string? Title { get; set; }

    public string? Summary { get; set; }

    /// <summary>The node's text: a scene's script, a beat's description.</summary>
    public string? Body { get; set; }

    /// <summary>A comic panel's script (#295): what is spoken, the caption box, sound effects, notes for the artist.
    /// Only a panel holds them; <see cref="Body"/> is its visual description.</summary>
    public string? Dialogue { get; set; }

    public string? Caption { get; set; }

    public string? Sfx { get; set; }

    public string? Notes { get; set; }

    /// <summary>Its place among its siblings, renumbered 0, 1, 2 on every move.</summary>
    public int SortOrder { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>The edit version (ADR 0043), as <see cref="ProjectEpisode.Version"/>.</summary>
    public int Version { get; set; } = 1;

    /// <summary>How settled the author says this node is (#598), Lore's own lifecycle. One node only: never inherited.</summary>
    public Lore.CanonStatus CanonStatus { get; set; } = Lore.CanonStatus.Draft;

    /// <summary>The lore entry of its universe this node names (#665), or null. Deliberately not a foreign key, as
    /// <see cref="ProjectPanel.CanonEntityId"/>: an erased entry leaves the id behind, which reads as no link.</summary>
    public Guid? CanonEntityId { get; set; }
}

/// <summary>
/// The one picture of a comic page or panel (#295): the same columns and pipeline as
/// <see cref="Lore.EntityFieldImage"/>, keyed by its node. Cascades with the node; the delete routes sweep its objects.
/// </summary>
public sealed class ProjectNodeImage
{
    public Guid NodeId { get; set; }

    public ProjectNode? Node { get; set; }

    public Guid AssetId { get; set; }

    public required string OriginalKey { get; set; }

    public Guid CropId { get; set; }

    public required string CropKey { get; set; }

    public double CropX { get; set; }

    public double CropY { get; set; }

    public double CropWidth { get; set; }

    public double CropHeight { get; set; }

    public required string ContentType { get; set; }

    public string? FileName { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public long ByteSize { get; set; }

    public DateTime UploadedAt { get; set; }
}

/// <summary>Where a node's picture lives, by the rules of <see cref="Lore.EntityFieldImageKeys"/>.
///   universes/{universeId}/projects/{projectId}/nodes/{nodeId}/{assetId}/original.{ext}, .../crop-{cropId}.webp</summary>
public static class ProjectNodeImageKeys
{
    private static string Prefix(Guid universeId, Guid projectId, Guid nodeId, Guid assetId) =>
        $"universes/{universeId:D}/projects/{projectId:D}/nodes/{nodeId:D}/{assetId:D}";

    public static string Original(Guid universeId, Guid projectId, Guid nodeId, Guid assetId, string extension) =>
        $"{Prefix(universeId, projectId, nodeId, assetId)}/original.{extension}";

    public static string Crop(Guid universeId, Guid projectId, Guid nodeId, Guid assetId, Guid cropId) =>
        $"{Prefix(universeId, projectId, nodeId, assetId)}/crop-{cropId:D}.webp";
}

/// <summary>
/// One structure level a project defines for itself (#614): its key, its display label, its place and whether a parent
/// may skip it. Stored only once the author changes the levels (#615); until then a project resolves to its format's
/// defaults (<see cref="ProjectLevels"/>), whose ids are derived so a saved default keeps the id it was read with.
/// </summary>
public sealed class ProjectLevel
{
    public Guid Id { get; set; }

    /// <summary>The owning project, or null for a Writing story's level (#616); exactly one owner is set.</summary>
    public Guid? ProjectId { get; set; }

    public CreativeProject? Project { get; set; }

    /// <summary>The owning Writing story (#616).</summary>
    public Guid? StoryId { get; set; }

    public Stories.Story? Story { get; set; }

    /// <summary>What <see cref="ProjectNode.Level"/> holds. Never changes; a rename changes <see cref="Label"/>.</summary>
    public required string Key { get; set; }

    /// <summary>The author's word for the level, or null for the built-in localized word.</summary>
    public string? Label { get; set; }

    /// <summary>Its place in the hierarchy, 0 at the top.</summary>
    public int SortOrder { get; set; }

    /// <summary>True when a parent may skip this level and hold the next one directly.</summary>
    public bool IsOptional { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

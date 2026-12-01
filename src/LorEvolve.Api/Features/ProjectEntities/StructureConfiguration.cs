using LorEvolve.Api.Features.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>What a structure node may hold (#290).</summary>
public static class StructureLimits
{
    public const int LevelMaxLength = 24;

    /// <summary>The cap on an author's label for a level (#614).</summary>
    public const int LevelLabelMaxLength = 40;

    /// <summary>How many levels one project may define (#614).</summary>
    public const int MaxLevels = 12;

    /// <summary>How many nodes one project may hold in all, so one project cannot grow without bound.</summary>
    public const int MaxNodesPerProject = 5_000;

    /// <summary>The cap on each of a panel's script fields (#295).</summary>
    public const int ScriptFieldMaxLength = 4_000;

    /// <summary>The levels that may hold a picture (#295).</summary>
    public static readonly string[] ArtLevels = ["page", "panel"];
}

public sealed class ProjectNodeConfiguration : IEntityTypeConfiguration<ProjectNode>
{
    public void Configure(EntityTypeBuilder<ProjectNode> builder)
    {
        builder.ToTable("ProjectNodes");
        builder.HasKey(node => node.Id);

        builder.Property(node => node.Level).IsRequired().HasMaxLength(StructureLimits.LevelMaxLength);
        builder.Property(node => node.Title).HasMaxLength(SeriesLimits.NameMaxLength);
        builder.Property(node => node.Summary).HasMaxLength(SeriesLimits.SummaryMaxLength);
        builder.Property(node => node.Body).HasMaxLength(SeriesLimits.ScriptMaxLength);
        builder.Property(node => node.Dialogue).HasMaxLength(StructureLimits.ScriptFieldMaxLength);
        builder.Property(node => node.Caption).HasMaxLength(StructureLimits.ScriptFieldMaxLength);
        builder.Property(node => node.Sfx).HasMaxLength(StructureLimits.ScriptFieldMaxLength);
        builder.Property(node => node.Notes).HasMaxLength(StructureLimits.ScriptFieldMaxLength);
        // No HasDefaultValue: it would read Idea (0) as unset. The migration sets Draft for existing rows.
        builder.Property(node => node.CanonStatus).HasConversion<int>();

        builder.HasOne(node => node.Project)
            .WithMany()
            .HasForeignKey(node => node.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // A node's subtree goes with it.
        builder.HasOne(node => node.Parent)
            .WithMany(node => node.Children)
            .HasForeignKey(node => node.ParentId)
            .OnDelete(DeleteBehavior.Cascade);

        // A Writing story's nodes (#616) go with the story and with the beat they sit under.
        builder.HasOne(node => node.Story)
            .WithMany()
            .HasForeignKey(node => node.StoryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(node => node.Beat)
            .WithMany()
            .HasForeignKey(node => node.BeatId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(table => table.HasCheckConstraint(
            "CK_ProjectNodes_Owner",
            "(\"ProjectId\" IS NOT NULL AND \"StoryId\" IS NULL AND \"BeatId\" IS NULL) OR (\"ProjectId\" IS NULL AND \"StoryId\" IS NOT NULL AND \"BeatId\" IS NOT NULL)"));

        builder.HasIndex(node => new { node.ProjectId, node.ParentId, node.SortOrder });
        builder.HasIndex(node => new { node.StoryId, node.BeatId, node.ParentId, node.SortOrder });
        builder.HasIndex(node => node.BeatId);
    }
}

public sealed class ProjectNodeImageConfiguration : IEntityTypeConfiguration<ProjectNodeImage>
{
    public void Configure(EntityTypeBuilder<ProjectNodeImage> builder)
    {
        builder.ToTable("ProjectNodeImages");
        builder.HasKey(image => image.NodeId);

        builder.Property(image => image.OriginalKey).IsRequired().HasMaxLength(StoredImageLimits.ObjectKeyMaxLength);
        builder.Property(image => image.CropKey).IsRequired().HasMaxLength(StoredImageLimits.ObjectKeyMaxLength);
        builder.Property(image => image.ContentType).IsRequired().HasMaxLength(StoredImageLimits.ContentTypeMaxLength);
        builder.Property(image => image.FileName).HasMaxLength(StoredImageLimits.FileNameMaxLength);

        builder.HasOne(image => image.Node)
            .WithOne()
            .HasForeignKey<ProjectNodeImage>(image => image.NodeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectLevelConfiguration : IEntityTypeConfiguration<ProjectLevel>
{
    public void Configure(EntityTypeBuilder<ProjectLevel> builder)
    {
        builder.ToTable("ProjectLevels");
        builder.HasKey(level => level.Id);

        builder.Property(level => level.Key).IsRequired().HasMaxLength(StructureLimits.LevelMaxLength);
        builder.Property(level => level.Label).HasMaxLength(StructureLimits.LevelLabelMaxLength);

        builder.HasOne(level => level.Project)
            .WithMany()
            .HasForeignKey(level => level.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(level => level.Story)
            .WithMany()
            .HasForeignKey(level => level.StoryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(table => table.HasCheckConstraint(
            "CK_ProjectLevels_Owner",
            "(\"ProjectId\" IS NULL) <> (\"StoryId\" IS NULL)"));

        builder.HasIndex(level => new { level.ProjectId, level.Key }).IsUnique();
        builder.HasIndex(level => new { level.ProjectId, level.SortOrder });
        builder.HasIndex(level => new { level.StoryId, level.Key }).IsUnique();
        builder.HasIndex(level => new { level.StoryId, level.SortOrder });
    }
}

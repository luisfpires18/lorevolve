using LorEvolve.Api.Features.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LorEvolve.Api.Features.Lore;

/// <summary>Schema for an audio field's track: one row per (entry, field).</summary>
public sealed class EntityFieldAudioConfiguration : IEntityTypeConfiguration<EntityFieldAudio>
{
    public void Configure(EntityTypeBuilder<EntityFieldAudio> builder)
    {
        builder.ToTable("EntityFieldAudios");
        builder.HasKey(audio => new { audio.EntityId, audio.FieldDefinitionId });

        builder.Property(audio => audio.ObjectKey)
            .IsRequired()
            .HasMaxLength(StoredImageLimits.ObjectKeyMaxLength);
        builder.Property(audio => audio.ContentType)
            .IsRequired()
            .HasMaxLength(StoredImageLimits.ContentTypeMaxLength);
        builder.Property(audio => audio.FileName)
            .HasMaxLength(StoredImageLimits.FileNameMaxLength);

        builder.HasOne(audio => audio.Entity)
            .WithMany()
            .HasForeignKey(audio => audio.EntityId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(audio => audio.FieldDefinition)
            .WithMany()
            .HasForeignKey(audio => audio.FieldDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(audio => audio.FieldDefinitionId);
    }
}

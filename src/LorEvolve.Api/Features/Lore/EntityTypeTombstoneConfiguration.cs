using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LorEvolve.Api.Features.Lore;

/// <summary>Schema for <see cref="EntityTypeTombstone"/>: one row per deleted type, gone with the type.</summary>
public sealed class EntityTypeTombstoneConfiguration : IEntityTypeConfiguration<EntityTypeTombstone>
{
    public void Configure(EntityTypeBuilder<EntityTypeTombstone> builder)
    {
        builder.ToTable("EntityTypeTombstones");
        builder.HasKey(tombstone => tombstone.EntityTypeId);

        builder.Property(tombstone => tombstone.OriginalName)
            .IsRequired()
            .HasMaxLength(LoreLimits.NameMaxLength);

        builder.HasOne<EntityType>()
            .WithOne(type => type.Tombstone)
            .HasForeignKey<EntityTypeTombstone>(tombstone => tombstone.EntityTypeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

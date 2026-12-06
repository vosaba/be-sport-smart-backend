using Bss.Athletes.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class AthleteShareLinkConfiguration : IEntityTypeConfiguration<AthleteShareLink>
{
    /// <summary>The partial unique index: one active (not turned off) link per athlete.</summary>
    public const string ActiveLinkIndexName = "IX_AthleteShareLinks_AthleteId_Active";

    public void Configure(EntityTypeBuilder<AthleteShareLink> builder)
    {
        builder.ToTable("AthleteShareLinks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Ignore(x => x.IsActive);

        // SHA-256 of the code (32 bytes); the code itself is never stored. Looked up by this index.
        builder.Property(x => x.CodeHash).HasColumnType("bytea").IsRequired();
        builder.HasIndex(x => x.CodeHash).IsUnique();

        builder.HasIndex(x => x.AthleteId)
            .IsUnique()
            .HasFilter("\"RevokedAt\" IS NULL")
            .HasDatabaseName(ActiveLinkIndexName);

        // Deleting an athlete (or the account, through its athletes) deletes its links.
        builder.HasOne<Athlete>()
            .WithMany()
            .HasForeignKey(x => x.AthleteId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using System.Text.Json;
using Bss.Athletes.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class AthleteConfiguration : IEntityTypeConfiguration<Athlete>
{
    private static readonly JsonSerializerOptions PlaysJson = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<Athlete> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.ParentUserId);

        builder.Property(x => x.Name).HasMaxLength(40).IsRequired();
        builder.Property(x => x.Gender).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Colour).HasMaxLength(16).IsRequired();
        builder.Property(x => x.ConsentVersion).HasMaxLength(32).IsRequired();

        // [{ "sport": "volleyball", "position": "volleyball_setter" }], at most 5.
        builder.Property(x => x.Plays)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                plays => JsonSerializer.Serialize(plays, PlaysJson),
                json => JsonSerializer.Deserialize<List<AthletePlay>>(json, PlaysJson) ?? new List<AthletePlay>(),
                new ValueComparer<List<AthletePlay>>(
                    (a, b) => a!.SequenceEqual(b!),
                    plays => plays.Aggregate(0, (hash, play) => HashCode.Combine(hash, play.GetHashCode())),
                    plays => plays.ToList()));

        builder.HasMany<AthleteMeasureValue>()
            .WithOne()
            .HasForeignKey(x => x.AthleteId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

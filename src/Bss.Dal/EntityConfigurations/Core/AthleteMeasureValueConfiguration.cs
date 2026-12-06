using Bss.Athletes.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class AthleteMeasureValueConfiguration : IEntityTypeConfiguration<AthleteMeasureValue>
{
    public void Configure(EntityTypeBuilder<AthleteMeasureValue> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        // One row per athlete, measure and day: a second save the same day replaces it (and two quick saves can't
        // leave two rows).
        builder.HasIndex(x => new { x.AthleteId, x.MeasureName, x.MeasuredOn }).IsUnique();

        builder.Property(x => x.MeasureName).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Value).HasMaxLength(64);
        builder.Property(x => x.Notation).HasMaxLength(16);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Ignore(x => x.HasValue);
    }
}

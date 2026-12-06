using System.Text.Json;
using Bss.Athletes.Models;
using Bss.CombineDay.Models;
using Bss.CombineDay.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class CombineDayRequestConfiguration : IEntityTypeConfiguration<CombineDayRequest>
{
    private static readonly JsonSerializerOptions DaysJson = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<CombineDayRequest> builder)
    {
        builder.ToTable("CombineDayRequests");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.ParentUserId);

        builder.Property(x => x.Zip).HasMaxLength(CombineDayRequest.ZipMaxLength).IsRequired();
        builder.Property(x => x.Phone).HasMaxLength(CombineDayRequest.PhoneMaxLength).IsRequired();
        builder.Property(x => x.StaffNote).HasMaxLength(CombineDayRequest.StaffNoteMaxLength);

        // ["Sat", "Sun"]
        builder.Property(x => x.PreferredDays)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                days => JsonSerializer.Serialize(days, DaysJson),
                json => JsonSerializer.Deserialize<List<string>>(json, DaysJson) ?? new List<string>(),
                new ValueComparer<List<string>>(
                    (a, b) => a!.SequenceEqual(b!),
                    days => days.Aggregate(0, (hash, day) => HashCode.Combine(hash, day.GetHashCode())),
                    days => days.ToList()));

        builder.HasMany(x => x.Tickets)
            .WithOne()
            .HasForeignKey(x => x.RequestId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CombineDayTicketConfiguration : IEntityTypeConfiguration<CombineDayTicket>
{
    public void Configure(EntityTypeBuilder<CombineDayTicket> builder)
    {
        builder.ToTable("CombineDayTickets");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.CancelReason).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ParentReason).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.TimeZoneId).HasMaxLength(CombineDayTicket.TimeZoneIdMaxLength);
        builder.Property(x => x.PlaceName).HasMaxLength(CombineDayTicket.PlaceNameMaxLength);
        builder.Property(x => x.PlaceAddress).HasMaxLength(CombineDayTicket.PlaceAddressMaxLength);

        builder.HasIndex(x => x.AthleteId);

        // At most one open ticket per athlete.
        builder.HasIndex(x => x.AthleteId, CombineDayRequestService.OpenTicketIndexName)
            .IsUnique()
            .HasFilter("\"AthleteId\" IS NOT NULL AND \"Status\" IN ('Requested', 'RescheduleRequested', 'Confirmed')");

        // Deleting an athlete keeps the ticket for staff, without the athlete.
        builder.HasOne<Athlete>()
            .WithMany()
            .HasForeignKey(x => x.AthleteId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

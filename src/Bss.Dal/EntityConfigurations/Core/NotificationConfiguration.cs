using Bss.Athletes.Models;
using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Data).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.DedupKey).HasMaxLength(200).IsRequired();

        builder.HasIndex(x => x.DedupKey).IsUnique().HasDatabaseName(INotificationWriter.DedupKeyIndexName);

        // GetNotifications: the parent's newest first.
        builder.HasIndex(x => new { x.ParentUserId, x.CreatedAt }).IsDescending(false, true);

        // Deleting an athlete deletes its notifications.
        builder.HasOne<Athlete>()
            .WithMany()
            .HasForeignKey(x => x.AthleteId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.ToTable("NotificationPreferences");
        builder.HasKey(x => x.ParentUserId);
        builder.Property(x => x.ParentUserId).ValueGeneratedNever();
    }
}

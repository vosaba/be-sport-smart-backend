using Bss.Notifications.Abstractions;
using Bss.Notifications.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bss.Dal.EntityConfigurations.Core;

public class EmailOutboxItemConfiguration : IEntityTypeConfiguration<EmailOutboxItem>
{
    public void Configure(EntityTypeBuilder<EmailOutboxItem> builder)
    {
        builder.ToTable("EmailOutboxItems");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Template).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.SkipReason).HasMaxLength(32);
        builder.Property(x => x.LastError).HasMaxLength(200);
        builder.Property(x => x.Data).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.DedupKey).HasMaxLength(200).IsRequired();

        builder.HasIndex(x => x.DedupKey).IsUnique().HasDatabaseName(IEmailOutbox.DedupKeyIndexName);

        // The dispatcher's claim (Pending, due first) and the cleanup.
        builder.HasIndex(x => new { x.Status, x.NextAttemptAt });

        // Account deletion removes a parent's rows (G5-C3's contributor).
        builder.HasIndex(x => x.ParentUserId);
    }
}

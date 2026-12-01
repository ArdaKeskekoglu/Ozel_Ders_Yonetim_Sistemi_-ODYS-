using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(a => a.ActorId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(a => a.EntityType)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(a => a.EntityId)
            .IsRequired();

        builder.Property(a => a.Action)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(a => a.OccurredAtUtc)
            .IsRequired();

        builder.Property(a => a.ChangeSummary)
            .IsRequired()
            .HasMaxLength(1000);

        builder.HasIndex(a => new { a.TeacherId, a.EntityType, a.EntityId, a.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_Teacher_Entity_OccurredAtUtc");

        builder.HasIndex(a => new { a.TeacherId, a.OccurredAtUtc })
            .HasDatabaseName("IX_AuditLogs_Teacher_OccurredAtUtc");
    }
}

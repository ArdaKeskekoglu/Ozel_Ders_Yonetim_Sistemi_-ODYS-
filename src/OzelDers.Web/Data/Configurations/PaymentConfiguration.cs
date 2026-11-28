using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Data.Configurations;

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(p => p.StudentId)
            .IsRequired();

        builder.Property(p => p.Amount)
            .IsRequired()
            .HasPrecision(18, 2);

        builder.Property(p => p.ReceivedAtUtc)
            .IsRequired();

        builder.Property(p => p.Method)
            .IsRequired()
            .HasDefaultValue(PaymentMethod.Cash);

        builder.Property(p => p.Note)
            .HasMaxLength(500);

        builder.Property(p => p.VoidedAtUtc);

        builder.Property(p => p.VoidReason)
            .HasMaxLength(500);

        builder.HasIndex(p => new { p.StudentId, p.ReceivedAtUtc })
            .HasDatabaseName("IX_Payments_StudentId_ReceivedAtUtc");

        builder.HasIndex(p => new { p.TeacherId, p.ReceivedAtUtc })
            .HasDatabaseName("IX_Payments_TeacherId_ReceivedAtUtc");

        builder.HasOne(p => p.Teacher)
            .WithMany()
            .HasForeignKey(p => p.TeacherId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Student)
            .WithMany()
            .HasForeignKey(p => p.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

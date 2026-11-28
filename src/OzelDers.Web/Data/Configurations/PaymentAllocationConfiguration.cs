using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ToTable("PaymentAllocations");

        builder.HasKey(pa => pa.Id);

        builder.Property(pa => pa.PaymentId)
            .IsRequired();

        builder.Property(pa => pa.LessonChargeId)
            .IsRequired();

        builder.Property(pa => pa.Amount)
            .IsRequired()
            .HasPrecision(18, 2);

        builder.HasIndex(pa => pa.PaymentId)
            .HasDatabaseName("IX_PaymentAllocations_PaymentId");

        builder.HasIndex(pa => pa.LessonChargeId)
            .HasDatabaseName("IX_PaymentAllocations_LessonChargeId");

        builder.HasOne(pa => pa.Payment)
            .WithMany(p => p.Allocations)
            .HasForeignKey(pa => pa.PaymentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(pa => pa.LessonCharge)
            .WithMany(lc => lc.PaymentAllocations)
            .HasForeignKey(pa => pa.LessonChargeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

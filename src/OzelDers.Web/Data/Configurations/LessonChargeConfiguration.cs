using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Data.Configurations;

public class LessonChargeConfiguration : IEntityTypeConfiguration<LessonCharge>
{
    public void Configure(EntityTypeBuilder<LessonCharge> builder)
    {
        builder.ToTable("LessonCharges");

        builder.HasKey(lc => lc.Id);

        builder.Property(lc => lc.LessonId)
            .IsRequired();

        builder.Property(lc => lc.Amount)
            .IsRequired()
            .HasPrecision(18, 2);

        builder.Property(lc => lc.State)
            .IsRequired()
            .HasDefaultValue(LessonChargeState.Active);

        builder.Property(lc => lc.Reason)
            .HasMaxLength(500);

        builder.Property(lc => lc.AccruedAtUtc)
            .IsRequired();

        // BR-15: Tek bir ders oturumu (LessonId) için çift tahakkuk oluşmasını veritabanı düzeyinde engelleyen benzersiz indeks
        builder.HasIndex(lc => lc.LessonId)
            .IsUnique()
            .HasDatabaseName("IX_LessonCharges_LessonId");

        builder.HasIndex(lc => lc.State)
            .HasDatabaseName("IX_LessonCharges_State");

        builder.HasOne(lc => lc.Lesson)
            .WithOne(l => l.Charge)
            .HasForeignKey<LessonCharge>(lc => lc.LessonId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

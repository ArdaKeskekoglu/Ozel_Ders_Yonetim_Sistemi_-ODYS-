using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class AvailabilityExceptionConfiguration : IEntityTypeConfiguration<AvailabilityException>
{
    public void Configure(EntityTypeBuilder<AvailabilityException> builder)
    {
        builder.ToTable("AvailabilityExceptions", t =>
        {
            t.HasCheckConstraint(
                "CK_AvailabilityExceptions_TimeRange",
                "([StartLocalTime] IS NULL AND [EndLocalTime] IS NULL) OR ([StartLocalTime] IS NOT NULL AND [EndLocalTime] IS NOT NULL AND [EndLocalTime] > [StartLocalTime])");
        });

        builder.HasKey(ae => ae.Id);

        builder.Property(ae => ae.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(ae => ae.Date)
            .IsRequired();

        builder.Property(ae => ae.IsAvailable)
            .IsRequired();

        builder.Property(ae => ae.Reason)
            .HasMaxLength(300);

        builder.HasOne(ae => ae.Teacher)
            .WithMany()
            .HasForeignKey(ae => ae.TeacherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(ae => ae.Student)
            .WithMany()
            .HasForeignKey(ae => ae.StudentId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(ae => new { ae.TeacherId, ae.StudentId, ae.Date })
            .HasDatabaseName("IX_AvailabilityExceptions_Teacher_Student_Date");
    }
}

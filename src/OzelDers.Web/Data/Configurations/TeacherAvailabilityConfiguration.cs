using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class TeacherAvailabilityConfiguration : IEntityTypeConfiguration<TeacherAvailability>
{
    public void Configure(EntityTypeBuilder<TeacherAvailability> builder)
    {
        builder.ToTable("TeacherAvailabilities", t =>
        {
            t.HasCheckConstraint("CK_TeacherAvailabilities_TimeRange", "[EndLocalTime] > [StartLocalTime]");
        });

        builder.HasKey(ta => ta.Id);

        builder.Property(ta => ta.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(ta => ta.DayOfWeek)
            .IsRequired();

        builder.Property(ta => ta.StartLocalTime)
            .IsRequired();

        builder.Property(ta => ta.EndLocalTime)
            .IsRequired();

        builder.HasOne(ta => ta.Teacher)
            .WithMany()
            .HasForeignKey(ta => ta.TeacherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(ta => new { ta.TeacherId, ta.DayOfWeek, ta.StartLocalTime })
            .HasDatabaseName("IX_TeacherAvailabilities_Teacher_Day_Start");
    }
}

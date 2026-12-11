using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class ScheduleDraftConfiguration : IEntityTypeConfiguration<ScheduleDraft>
{
    public void Configure(EntityTypeBuilder<ScheduleDraft> builder)
    {
        builder.ToTable("ScheduleDrafts");

        builder.HasKey(d => d.Id);

        builder.Property(d => d.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(d => d.WeekStartDate)
            .IsRequired();

        builder.Property(d => d.Status)
            .IsRequired();

        builder.Property(d => d.Version)
            .IsRequired();

        builder.Property(d => d.InputFingerprint)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(d => d.SelectedStudentSubjectIdsCsv)
            .HasMaxLength(2000);

        builder.Property(d => d.MovableLessonIdsCsv)
            .HasMaxLength(2000);

        builder.HasOne(d => d.Teacher)
            .WithMany()
            .HasForeignKey(d => d.TeacherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => new { d.TeacherId, d.WeekStartDate, d.Status })
            .HasDatabaseName("IX_ScheduleDrafts_Teacher_Week_Status");
    }
}

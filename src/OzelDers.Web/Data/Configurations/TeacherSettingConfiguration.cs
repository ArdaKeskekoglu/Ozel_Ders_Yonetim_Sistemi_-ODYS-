using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class TeacherSettingConfiguration : IEntityTypeConfiguration<TeacherSetting>
{
    public void Configure(EntityTypeBuilder<TeacherSetting> builder)
    {
        builder.ToTable("TeacherSettings", t =>
        {
            t.HasCheckConstraint("CK_TeacherSettings_DefaultDurationMinutes", "[DefaultDurationMinutes] >= 15 AND [DefaultDurationMinutes] <= 240");
            t.HasCheckConstraint("CK_TeacherSettings_MinimumBreakMinutes", "[MinimumBreakMinutes] >= 0 AND [MinimumBreakMinutes] <= 120");
            t.HasCheckConstraint("CK_TeacherSettings_MaxDailyTeachingMinutes", "[MaxDailyTeachingMinutes] >= 30 AND [MaxDailyTeachingMinutes] <= 720");
        });

        builder.HasKey(ts => ts.Id);

        builder.Property(ts => ts.TeacherId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(ts => ts.DefaultDurationMinutes)
            .IsRequired();

        builder.Property(ts => ts.MinimumBreakMinutes)
            .IsRequired();

        builder.Property(ts => ts.MaxDailyTeachingMinutes)
            .IsRequired();

        builder.Property(ts => ts.NotificationsEnabled)
            .IsRequired();

        builder.HasOne(ts => ts.Teacher)
            .WithMany()
            .HasForeignKey(ts => ts.TeacherId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(ts => ts.TeacherId)
            .IsUnique()
            .HasDatabaseName("UX_TeacherSettings_TeacherId");
    }
}

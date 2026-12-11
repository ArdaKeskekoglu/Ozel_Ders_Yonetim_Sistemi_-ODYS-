using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class ScheduleDraftLessonConfiguration : IEntityTypeConfiguration<ScheduleDraftLesson>
{
    public void Configure(EntityTypeBuilder<ScheduleDraftLesson> builder)
    {
        builder.ToTable("ScheduleDraftLessons", t =>
        {
            t.HasCheckConstraint("CK_ScheduleDraftLessons_TimeRange", "[EndUtc] > [StartUtc]");
        });

        builder.HasKey(dl => dl.Id);

        builder.Property(dl => dl.DraftId)
            .IsRequired();

        builder.Property(dl => dl.StudentSubjectId)
            .IsRequired();

        builder.Property(dl => dl.StartUtc)
            .IsRequired();

        builder.Property(dl => dl.EndUtc)
            .IsRequired();

        builder.Property(dl => dl.Action)
            .IsRequired();

        builder.Property(dl => dl.ValidationStatus)
            .IsRequired()
            .HasMaxLength(64);

        builder.HasOne(dl => dl.Draft)
            .WithMany(d => d.Lessons)
            .HasForeignKey(dl => dl.DraftId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(dl => dl.StudentSubject)
            .WithMany()
            .HasForeignKey(dl => dl.StudentSubjectId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(dl => dl.ExistingLesson)
            .WithMany()
            .HasForeignKey(dl => dl.ExistingLessonId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(dl => new { dl.DraftId, dl.StartUtc })
            .HasDatabaseName("IX_ScheduleDraftLessons_Draft_StartUtc");
    }
}

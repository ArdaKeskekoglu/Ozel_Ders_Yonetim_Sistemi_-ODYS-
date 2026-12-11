using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data.Configurations;

public class StudentAvailabilityConfiguration : IEntityTypeConfiguration<StudentAvailability>
{
    public void Configure(EntityTypeBuilder<StudentAvailability> builder)
    {
        builder.ToTable("StudentAvailabilities", t =>
        {
            t.HasCheckConstraint("CK_StudentAvailabilities_TimeRange", "[EndLocalTime] > [StartLocalTime]");
        });

        builder.HasKey(sa => sa.Id);

        builder.Property(sa => sa.StudentId)
            .IsRequired();

        builder.Property(sa => sa.DayOfWeek)
            .IsRequired();

        builder.Property(sa => sa.StartLocalTime)
            .IsRequired();

        builder.Property(sa => sa.EndLocalTime)
            .IsRequired();

        builder.HasOne(sa => sa.Student)
            .WithMany()
            .HasForeignKey(sa => sa.StudentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(sa => new { sa.StudentId, sa.DayOfWeek, sa.StartLocalTime })
            .HasDatabaseName("IX_StudentAvailabilities_Student_Day_Start");
    }
}

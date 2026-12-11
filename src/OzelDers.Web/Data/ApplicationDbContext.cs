using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Domain.Common;
using OzelDers.Web.Domain.Entities;

namespace OzelDers.Web.Data;

/// <summary>
/// Özel Ders Yönetim Sistemi (ÖDYS) ana Entity Framework Core ve ASP.NET Core Identity veritabanı bağlamı.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Student> Students => Set<Student>();

    public DbSet<Subject> Subjects => Set<Subject>();

    public DbSet<StudentSubject> StudentSubjects => Set<StudentSubject>();

    public DbSet<Lesson> Lessons => Set<Lesson>();

    public DbSet<LessonCharge> LessonCharges => Set<LessonCharge>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<TeacherAvailability> TeacherAvailabilities => Set<TeacherAvailability>();

    public DbSet<StudentAvailability> StudentAvailabilities => Set<StudentAvailability>();

    public DbSet<TeacherSetting> TeacherSettings => Set<TeacherSetting>();

    public DbSet<AvailabilityException> AvailabilityExceptions => Set<AvailabilityException>();

    public DbSet<ScheduleDraft> ScheduleDrafts => Set<ScheduleDraft>();

    public DbSet<ScheduleDraftLesson> ScheduleDraftLessons => Set<ScheduleDraftLesson>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyAuditTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyAuditTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyAuditTimestamps()
    {
        var utcNow = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.CreatedAtUtc == default)
                {
                    entry.Entity.CreatedAtUtc = utcNow;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = utcNow;
            }
        }

        foreach (var userEntry in ChangeTracker.Entries<ApplicationUser>())
        {
            if (userEntry.State == EntityState.Added)
            {
                if (userEntry.Entity.CreatedAtUtc == default)
                {
                    userEntry.Entity.CreatedAtUtc = utcNow;
                }

                if (string.IsNullOrWhiteSpace(userEntry.Entity.DisplayName))
                {
                    userEntry.Entity.DisplayName = userEntry.Entity.FullName;
                }
            }
            else if (userEntry.State == EntityState.Modified)
            {
                userEntry.Entity.UpdatedAtUtc = utcNow;
            }
        }
    }
}

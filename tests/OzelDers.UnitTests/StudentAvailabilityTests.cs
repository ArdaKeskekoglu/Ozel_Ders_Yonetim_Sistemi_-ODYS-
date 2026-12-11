using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.UnitTests;

public class StudentAvailabilityTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task StudentWeeklySlots_AddUpdateDeleteAndOverlapChecks_WorkCorrectly()
    {
        await using var context = CreateDbContext(nameof(StudentWeeklySlots_AddUpdateDeleteAndOverlapChecks_WorkCorrectly));
        var student = new Student { TeacherId = "teacher-1", FirstName = "Elif", LastName = "Kaya" };
        context.Students.Add(student);
        await context.SaveChangesAsync();

        var service = new StudentAvailabilityService(context);

        // 1. Geçerli iki ayrı blok ekle (Pazartesi 15:00-17:00 ve 18:00-20:00)
        var s1 = await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(15, 0),
            EndLocalTime = new TimeOnly(17, 0)
        });
        var s2 = await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(18, 0),
            EndLocalTime = new TimeOnly(20, 0)
        });
        Assert.True(s1.Succeeded && s2.Succeeded);

        // 2. Çakışan blok ekleme reddedilmeli
        var overlapAdd = await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(16, 30),
            EndLocalTime = new TimeOnly(18, 30)
        });
        Assert.False(overlapAdd.Succeeded);

        var page = await service.GetStudentAvailabilityPageAsync("teacher-1", student.Id);
        Assert.NotNull(page);
        var mondaySlots = page.Days.Single(d => d.DayOfWeek == DayOfWeek.Monday).Slots;
        Assert.Equal(2, mondaySlots.Count);

        // 3. İlk bloğu ikinci blokla çakışacak şekilde güncelleme reddedilmeli (FR-055)
        var overlapUpdate = await service.UpdateWeeklySlotAsync("teacher-1", new UpdateStudentAvailabilitySlotInputViewModel
        {
            SlotId = mondaySlots[0].Id,
            StudentId = student.Id,
            StartLocalTime = new TimeOnly(15, 0),
            EndLocalTime = new TimeOnly(18, 30)
        });
        Assert.False(overlapUpdate.Succeeded);

        // 4. Geçerli güncelleme (15:00-17:00 -> 15:30-17:30)
        var validUpdate = await service.UpdateWeeklySlotAsync("teacher-1", new UpdateStudentAvailabilitySlotInputViewModel
        {
            SlotId = mondaySlots[0].Id,
            StudentId = student.Id,
            StartLocalTime = new TimeOnly(15, 30),
            EndLocalTime = new TimeOnly(17, 30)
        });
        Assert.True(validUpdate.Succeeded);

        // 5. İkinci bloğu sil
        var deleted = await service.DeleteWeeklySlotAsync("teacher-1", student.Id, mondaySlots[1].Id);
        Assert.True(deleted.Succeeded);

        var reloaded = await service.GetStudentAvailabilityPageAsync("teacher-1", student.Id);
        var remainingSlot = Assert.Single(reloaded!.Days.Single(d => d.DayOfWeek == DayOfWeek.Monday).Slots);
        Assert.Equal(new TimeOnly(15, 30), remainingSlot.StartLocalTime);
        Assert.Equal(new TimeOnly(17, 30), remainingSlot.EndLocalTime);
    }

    [Fact]
    public async Task GetEffectiveWeeklyWindowsAsync_AppliesTemporaryExceptions_FullDayBlockPartialSplitAndExtraHours()
    {
        await using var context = CreateDbContext(nameof(GetEffectiveWeeklyWindowsAsync_AppliesTemporaryExceptions_FullDayBlockPartialSplitAndExtraHours));
        var student = new Student { TeacherId = "teacher-1", FirstName = "Mert", LastName = "Aydın" };
        context.Students.Add(student);
        await context.SaveChangesAsync();

        var service = new StudentAvailabilityService(context);

        // Düzenli müsaitlikler:
        // Pazartesi: 15:00 - 20:00
        // Salı: 16:00 - 19:00
        await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(15, 0),
            EndLocalTime = new TimeOnly(20, 0)
        });
        await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Tuesday,
            StartLocalTime = new TimeOnly(16, 0),
            EndLocalTime = new TimeOnly(19, 0)
        });

        // Hedef hafta: 14 Aralık 2026 (Pazartesi) .. 20 Aralık 2026 (Pazar)
        var monday = new DateOnly(2026, 12, 14);
        var tuesday = new DateOnly(2026, 12, 15);
        var wednesday = new DateOnly(2026, 12, 16);

        // Pazartesi 17:00 - 18:00 kısmi kapalı -> 15:00-17:00 ve 18:00-20:00 olarak bölünmeli
        Assert.True((await service.AddExceptionAsync("teacher-1", new AddStudentAvailabilityExceptionInputViewModel
        {
            StudentId = student.Id,
            Date = monday,
            IsAvailable = false,
            StartLocalTime = new TimeOnly(17, 0),
            EndLocalTime = new TimeOnly(18, 0),
            Reason = "Kısa okul etkinliği"
        })).Succeeded);

        // Salı tüm gün müsait değil -> Salı tamamen boş olmalı
        Assert.True((await service.AddExceptionAsync("teacher-1", new AddStudentAvailabilityExceptionInputViewModel
        {
            StudentId = student.Id,
            Date = tuesday,
            IsAvailable = false,
            Reason = "Sınav"
        })).Succeeded);

        // Çarşamba (normalde düzenli müsaitliği yok) 10:00 - 12:00 ek müsaitlik
        Assert.True((await service.AddExceptionAsync("teacher-1", new AddStudentAvailabilityExceptionInputViewModel
        {
            StudentId = student.Id,
            Date = wednesday,
            IsAvailable = true,
            StartLocalTime = new TimeOnly(10, 0),
            EndLocalTime = new TimeOnly(12, 0),
            Reason = "Ek etüt uygunluğu"
        })).Succeeded);

        var windows = await service.GetEffectiveWeeklyWindowsAsync("teacher-1", student.Id, monday);

        // Beklenen efektif pencereler:
        // 1) Pazartesi 15:00 - 17:00
        // 2) Pazartesi 18:00 - 20:00
        // 3) Çarşamba 10:00 - 12:00
        Assert.Equal(3, windows.Count);
        Assert.Equal(new EffectiveTimeWindow(monday, new TimeOnly(15, 0), new TimeOnly(17, 0)), windows[0]);
        Assert.Equal(new EffectiveTimeWindow(monday, new TimeOnly(18, 0), new TimeOnly(20, 0)), windows[1]);
        Assert.Equal(new EffectiveTimeWindow(wednesday, new TimeOnly(10, 0), new TimeOnly(12, 0)), windows[2]);
    }

    [Fact]
    public async Task StudentAvailability_EnforcesTeacherOwnershipIsolation()
    {
        await using var context = CreateDbContext(nameof(StudentAvailability_EnforcesTeacherOwnershipIsolation));
        var student = new Student { TeacherId = "teacher-1", FirstName = "Zeynep", LastName = "Demir" };
        context.Students.Add(student);
        await context.SaveChangesAsync();

        var service = new StudentAvailabilityService(context);

        await service.AddWeeklySlotAsync("teacher-1", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Friday,
            StartLocalTime = new TimeOnly(16, 0),
            EndLocalTime = new TimeOnly(18, 0)
        });

        // Başka öğretmen görüntüleyememeli, ekleyememeli, silememeli ve efektif pencereleri okuyamamalı
        Assert.Null(await service.GetStudentAvailabilityPageAsync("teacher-2", student.Id));
        Assert.Empty(await service.GetEffectiveWeeklyWindowsAsync("teacher-2", student.Id, new DateOnly(2026, 12, 14)));

        var unauthAdd = await service.AddWeeklySlotAsync("teacher-2", new AddStudentAvailabilitySlotInputViewModel
        {
            StudentId = student.Id,
            DayOfWeek = DayOfWeek.Saturday,
            StartLocalTime = new TimeOnly(10, 0),
            EndLocalTime = new TimeOnly(12, 0)
        });
        Assert.False(unauthAdd.Succeeded);
    }
}

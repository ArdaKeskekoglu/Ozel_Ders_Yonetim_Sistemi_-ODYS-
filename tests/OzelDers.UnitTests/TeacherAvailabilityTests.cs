using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.UnitTests;

public class TeacherAvailabilityTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task AddWeeklySlotAsync_ValidNonOverlappingSlots_StoresCorrectlyAndSupportsClearDay()
    {
        await using var context = CreateDbContext(nameof(AddWeeklySlotAsync_ValidNonOverlappingSlots_StoresCorrectlyAndSupportsClearDay));
        var service = new TeacherAvailabilityService(context);

        var morning = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(12, 0)
        });
        Assert.True(morning.Succeeded);

        // Bitişik aralık (12:00 - 17:00) çakışma değildir ve kabul edilmelidir
        var afternoon = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(12, 0),
            EndLocalTime = new TimeOnly(17, 0)
        });
        Assert.True(afternoon.Succeeded);

        var page = await service.GetAvailabilityPageAsync("teacher-1");
        Assert.Equal(1, page.WorkingDayCount);
        Assert.Equal(480, page.TotalWeeklyMinutes); // 3 sa + 5 sa = 8 sa = 480 dk
        var monday = page.Days.Single(d => d.DayOfWeek == DayOfWeek.Monday);
        Assert.Equal(2, monday.Slots.Count);

        // Pazartesi çalışılmayan gün yapılabilir (FR-050)
        var clearResult = await service.ClearDaySlotsAsync("teacher-1", DayOfWeek.Monday);
        Assert.True(clearResult.Succeeded);

        var pageAfterClear = await service.GetAvailabilityPageAsync("teacher-1");
        Assert.Equal(0, pageAfterClear.WorkingDayCount);
        Assert.Equal(0, pageAfterClear.TotalWeeklyMinutes);
    }

    [Fact]
    public async Task AddWeeklySlotAsync_InvalidTimeRangeOrOverlap_IsRejected()
    {
        await using var context = CreateDbContext(nameof(AddWeeklySlotAsync_InvalidTimeRangeOrOverlap_IsRejected));
        var service = new TeacherAvailabilityService(context);

        // Bitiş <= Başlangıç reddedilmeli
        var reversed = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Tuesday,
            StartLocalTime = new TimeOnly(14, 0),
            EndLocalTime = new TimeOnly(13, 0)
        });
        Assert.False(reversed.Succeeded);

        // 15 dakikadan kısa aralık reddedilmeli
        var tooShort = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Tuesday,
            StartLocalTime = new TimeOnly(14, 0),
            EndLocalTime = new TimeOnly(14, 10)
        });
        Assert.False(tooShort.Succeeded);

        // Geçerli blok ekle: 10:00 - 14:00
        var valid = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Tuesday,
            StartLocalTime = new TimeOnly(10, 0),
            EndLocalTime = new TimeOnly(14, 0)
        });
        Assert.True(valid.Succeeded);

        // Çakışan blok reddedilmeli: 13:00 - 16:00
        var overlapping = await service.AddWeeklySlotAsync("teacher-1", new AddTeacherAvailabilitySlotInputViewModel
        {
            DayOfWeek = DayOfWeek.Tuesday,
            StartLocalTime = new TimeOnly(13, 0),
            EndLocalTime = new TimeOnly(16, 0)
        });
        Assert.False(overlapping.Succeeded);
        Assert.Contains("çakışıyor", string.Join(" ", overlapping.Errors), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ValidatesBoundsAndPersistsBreakAndDailyMax()
    {
        await using var context = CreateDbContext(nameof(UpdateSettingsAsync_ValidatesBoundsAndPersistsBreakAndDailyMax));
        var service = new TeacherAvailabilityService(context);

        // Negatif mola reddedilmeli
        var negativeBreak = await service.UpdateSettingsAsync("teacher-1", new UpdateTeacherSettingsInputViewModel
        {
            DefaultDurationMinutes = 60,
            MinimumBreakMinutes = -5,
            MaxDailyTeachingMinutes = 360
        });
        Assert.False(negativeBreak.Succeeded);

        // Günlük maksimum < varsayılan ders süresi reddedilmeli
        var illogicalMax = await service.UpdateSettingsAsync("teacher-1", new UpdateTeacherSettingsInputViewModel
        {
            DefaultDurationMinutes = 90,
            MinimumBreakMinutes = 15,
            MaxDailyTeachingMinutes = 60
        });
        Assert.False(illogicalMax.Succeeded);

        // Geçerli ayar kaydedilmeli (FR-051, FR-052)
        var saved = await service.UpdateSettingsAsync("teacher-1", new UpdateTeacherSettingsInputViewModel
        {
            DefaultDurationMinutes = 50,
            MinimumBreakMinutes = 10,
            MaxDailyTeachingMinutes = 300,
            NotificationsEnabled = false
        });
        Assert.True(saved.Succeeded);

        var page = await service.GetAvailabilityPageAsync("teacher-1");
        Assert.Equal(50, page.Settings.DefaultDurationMinutes);
        Assert.Equal(10, page.Settings.MinimumBreakMinutes);
        Assert.Equal(300, page.Settings.MaxDailyTeachingMinutes);
        Assert.False(page.Settings.NotificationsEnabled);
    }

    [Fact]
    public async Task AddExceptionAsync_ValidatesFullDayPartialAndConflicts_AndEnforcesTeacherIsolation()
    {
        await using var context = CreateDbContext(nameof(AddExceptionAsync_ValidatesFullDayPartialAndConflicts_AndEnforcesTeacherIsolation));
        var service = new TeacherAvailabilityService(context);

        var targetDate = new DateOnly(2026, 12, 20);

        // Özel çalışma saati saat aralığı olmadan reddedilmeli
        var missingTimes = await service.AddExceptionAsync("teacher-1", new AddTeacherAvailabilityExceptionInputViewModel
        {
            Date = targetDate,
            IsAvailable = true
        });
        Assert.False(missingTimes.Succeeded);

        // Yalnızca başlangıç saati girilmişse reddedilmeli
        var halfTime = await service.AddExceptionAsync("teacher-1", new AddTeacherAvailabilityExceptionInputViewModel
        {
            Date = targetDate,
            IsAvailable = false,
            StartLocalTime = new TimeOnly(10, 0)
        });
        Assert.False(halfTime.Succeeded);

        // Tüm gün izin kaydı başarılı olmalı
        var fullDayOff = await service.AddExceptionAsync("teacher-1", new AddTeacherAvailabilityExceptionInputViewModel
        {
            Date = targetDate,
            IsAvailable = false,
            Reason = "Yıllık izin"
        });
        Assert.True(fullDayOff.Succeeded);

        // Aynı güne ikinci istisna çakışma nedeniyle reddedilmeli
        var conflictOnFullDayOff = await service.AddExceptionAsync("teacher-1", new AddTeacherAvailabilityExceptionInputViewModel
        {
            Date = targetDate,
            IsAvailable = true,
            StartLocalTime = new TimeOnly(10, 0),
            EndLocalTime = new TimeOnly(12, 0)
        });
        Assert.False(conflictOnFullDayOff.Succeeded);

        // Başka öğretmen teacher-1'in istisnasını görememeli veya silememeli (FR-008)
        var t1Page = await service.GetAvailabilityPageAsync("teacher-1");
        var excId = Assert.Single(t1Page.Exceptions).Id;

        var t2Page = await service.GetAvailabilityPageAsync("teacher-2");
        Assert.Empty(t2Page.Exceptions);

        var unauthorizedDelete = await service.DeleteExceptionAsync("teacher-2", excId);
        Assert.False(unauthorizedDelete.Succeeded);

        // Kendi öğretmeni silebilmeli
        var authorizedDelete = await service.DeleteExceptionAsync("teacher-1", excId);
        Assert.True(authorizedDelete.Succeeded);
        Assert.Empty((await service.GetAvailabilityPageAsync("teacher-1")).Exceptions);
    }
}

using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.Services.Scheduling;
using OzelDers.Web.ViewModels.AutoSchedule;

namespace OzelDers.UnitTests;

public class ScheduleDraftPreviewTests
{
    private static readonly DateOnly Mon = new(2026, 12, 14);

    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    private static ScheduleDraftService CreateDraftService(ApplicationDbContext context)
    {
        var studentAvailability = new StudentAvailabilityService(context);
        var validator = new ScheduleRuleValidator();
        var solver = new WeeklyScheduleSolver(validator);
        var orchestrator = new AutoScheduleOrchestrator(context, studentAvailability, solver, TimeZoneInfo.Utc);
        return new ScheduleDraftService(context, orchestrator, TimeZoneInfo.Utc);
    }

    [Fact]
    public async Task GenerateAndSaveDraftAsync_PersistsDraftAndWeeklyPreview_WithoutAffectingLiveLessons()
    {
        await using var context = CreateDbContext(nameof(GenerateAndSaveDraftAsync_PersistsDraftAndWeeklyPreview_WithoutAffectingLiveLessons));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var ss = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2, IsActive = true };
        context.StudentSubjects.Add(ss);

        context.TeacherAvailabilities.Add(new TeacherAvailability
        {
            TeacherId = "teacher-1",
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(15, 0)
        });
        context.StudentAvailabilities.Add(new StudentAvailability
        {
            StudentId = ahmet.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(15, 0)
        });
        await context.SaveChangesAsync();

        var draftService = CreateDraftService(context);

        var createResult = await draftService.GenerateAndSaveDraftAsync("teacher-1", new GenerateScheduleDraftInputViewModel
        {
            WeekStartDate = Mon,
            SelectedStudentSubjectIds = new List<int> { ss.Id },
            SlotStepMinutes = 30
        });

        Assert.True(createResult.Succeeded);
        Assert.NotNull(createResult.DraftId);

        // Canlı Lessons tablosu kesinlikle boş/etkilenmemiş olmalı (FR-096)
        Assert.Equal(0, await context.Lessons.CountAsync());

        // Taslak önizlemesi 7 gün ve 2 yeni ders içermeli (FR-097)
        var preview = await draftService.GetDraftPreviewAsync("teacher-1", createResult.DraftId.Value);
        Assert.NotNull(preview);
        Assert.Equal(7, preview.Days.Count);
        Assert.Equal(2, preview.NewCount);
        Assert.Equal(0, preview.FixedCount);
        Assert.Equal(0, preview.MovedCount);
        Assert.Empty(preview.UnscheduledItems);

        // Öğretmen izolasyonu: başka öğretmen taslağı görememeli veya reddedememeli (FR-008)
        Assert.Null(await draftService.GetDraftPreviewAsync("teacher-2", createResult.DraftId.Value));
        var unauthDiscard = await draftService.DiscardDraftAsync("teacher-2", createResult.DraftId.Value);
        Assert.False(unauthDiscard.Succeeded);

        // Kendi öğretmeni taslağı reddedebilmeli (FR-101)
        var discard = await draftService.DiscardDraftAsync("teacher-1", createResult.DraftId.Value);
        Assert.True(discard.Succeeded);

        var afterDiscard = await draftService.GetDraftPreviewAsync("teacher-1", createResult.DraftId.Value);
        Assert.Equal(ScheduleDraftStatus.Discarded, afterDiscard!.Status);
        Assert.False(afterDiscard.CanModify);
    }
}

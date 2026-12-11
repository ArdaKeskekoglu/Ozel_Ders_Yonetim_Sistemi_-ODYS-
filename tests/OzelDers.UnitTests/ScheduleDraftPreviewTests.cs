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
        return new ScheduleDraftService(context, orchestrator, validator, TimeZoneInfo.Utc);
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

    [Fact]
    public async Task UpdateAndRemoveDraftLesson_AndGenerateAlternative_EnforceConstraintsAndPreservePreviousDraft()
    {
        await using var context = CreateDbContext(nameof(UpdateAndRemoveDraftLesson_AndGenerateAlternative_EnforceConstraintsAndPreservePreviousDraft));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var ss = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2, IsActive = true };
        context.StudentSubjects.Add(ss);

        // Öğretmen ve öğrenci Pazartesi 09:00-17:00 müsait
        context.TeacherAvailabilities.Add(new TeacherAvailability
        {
            TeacherId = "teacher-1",
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(17, 0)
        });
        context.TeacherSettings.Add(new TeacherSetting
        {
            TeacherId = "teacher-1",
            DefaultDurationMinutes = 60,
            MinimumBreakMinutes = 15,
            MaxDailyTeachingMinutes = 300
        });
        context.StudentAvailabilities.Add(new StudentAvailability
        {
            StudentId = ahmet.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(17, 0)
        });

        // Pazartesi 10:00-11:00 sabit bir mevcut ders
        var fixedLesson = Lesson.CreateFromStudentSubject(ss, new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(fixedLesson);
        await context.SaveChangesAsync();

        var draftService = CreateDraftService(context);

        var created = await draftService.GenerateAndSaveDraftAsync("teacher-1", new GenerateScheduleDraftInputViewModel
        {
            WeekStartDate = Mon,
            SelectedStudentSubjectIds = new List<int> { ss.Id },
            SlotStepMinutes = 30
        });
        Assert.True(created.Succeeded);

        var preview = await draftService.GetDraftPreviewAsync("teacher-1", created.DraftId!.Value);
        var monLessons = preview!.Days.Single(d => d.Date == Mon).Lessons;
        var fixedItem = Assert.Single(monLessons, l => l.Action == ScheduleDraftLessonAction.KeepFixed);
        var newItem = Assert.Single(monLessons, l => l.Action == ScheduleDraftLessonAction.New);

        // 1) Sabit dersin saatini değiştirme denemesi reddedilmeli (FR-093)
        var fixedEditAttempt = await draftService.UpdateDraftLessonTimeAsync("teacher-1", new UpdateDraftLessonTimeInputViewModel
        {
            DraftId = created.DraftId.Value,
            DraftLessonId = fixedItem.DraftLessonId,
            NewDate = Mon,
            NewStartLocalTime = new TimeOnly(14, 0)
        });
        Assert.False(fixedEditAttempt.Succeeded);

        // 2) Sabit dersle çakışan (10:30) veya mola ihlali yapan düzenleme reddedilmeli (FR-098)
        var overlappingEdit = await draftService.UpdateDraftLessonTimeAsync("teacher-1", new UpdateDraftLessonTimeInputViewModel
        {
            DraftId = created.DraftId.Value,
            DraftLessonId = newItem.DraftLessonId,
            NewDate = Mon,
            NewStartLocalTime = new TimeOnly(10, 30)
        });
        Assert.False(overlappingEdit.Succeeded);

        // 3) Geçerli düzenleme (14:00-15:00): Sürüm v1 -> v2 olmalı
        var validEdit = await draftService.UpdateDraftLessonTimeAsync("teacher-1", new UpdateDraftLessonTimeInputViewModel
        {
            DraftId = created.DraftId.Value,
            DraftLessonId = newItem.DraftLessonId,
            NewDate = Mon,
            NewStartLocalTime = new TimeOnly(14, 0)
        });
        Assert.True(validEdit.Succeeded);

        var afterEdit = await draftService.GetDraftPreviewAsync("teacher-1", created.DraftId.Value);
        Assert.Equal(2, afterEdit!.Version);
        var updatedNew = Assert.Single(afterEdit.Days.Single(d => d.Date == Mon).Lessons, l => l.DraftLessonId == newItem.DraftLessonId);
        Assert.Equal(new TimeOnly(14, 0), updatedNew.StartLocalTime);

        // 4) Alternatif öneri üret: önceki taslak korunur, yeni taslak VariantIndex = 1 ile oluşur (FR-099)
        var altResult = await draftService.GenerateAlternativeDraftAsync("teacher-1", created.DraftId.Value);
        Assert.True(altResult.Succeeded);
        Assert.NotNull(altResult.DraftId);
        Assert.NotEqual(created.DraftId.Value, altResult.DraftId.Value);

        var altPreview = await draftService.GetDraftPreviewAsync("teacher-1", altResult.DraftId.Value);
        Assert.NotNull(altPreview);
        Assert.Equal(1, altPreview.VariantIndex);
        Assert.Equal(2, await context.ScheduleDrafts.CountAsync());

        // 5) Yeni önerilen dersi taslaktan çıkarma (sabit ders çıkarılamaz)
        Assert.False((await draftService.RemoveDraftLessonAsync("teacher-1", created.DraftId.Value, fixedItem.DraftLessonId)).Succeeded);
        Assert.True((await draftService.RemoveDraftLessonAsync("teacher-1", created.DraftId.Value, newItem.DraftLessonId)).Succeeded);

        var afterRemove = await draftService.GetDraftPreviewAsync("teacher-1", created.DraftId.Value);
        Assert.Equal(3, afterRemove!.Version);
        Assert.Equal(0, afterRemove.NewCount);
        Assert.Equal(1, afterRemove.FixedCount);

        // Canlı takvimde hâlâ yalnızca başlangıçtaki 1 sabit ders olmalı
        Assert.Equal(1, await context.Lessons.CountAsync());
    }
}

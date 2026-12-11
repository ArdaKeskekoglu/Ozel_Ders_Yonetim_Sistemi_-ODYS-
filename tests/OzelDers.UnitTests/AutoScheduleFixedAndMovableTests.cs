using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.Services.Scheduling;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class AutoScheduleFixedAndMovableTests
{
    private static readonly DateOnly Mon = new(2026, 12, 14);

    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    private static AutoScheduleOrchestrator CreateOrchestrator(ApplicationDbContext context)
    {
        var studentAvailability = new StudentAvailabilityService(context);
        var validator = new ScheduleRuleValidator();
        var solver = new WeeklyScheduleSolver(validator);
        return new AutoScheduleOrchestrator(context, studentAvailability, solver, TimeZoneInfo.Utc);
    }

    [Fact]
    public async Task GenerateProposalAsync_FixedLessonStaysInPlace_AndMovableLessonRelocatesToUnblockTightStudent_WithoutMutatingLiveDb()
    {
        await using var context = CreateDbContext(nameof(GenerateProposalAsync_FixedLessonStaysInPlace_AndMovableLessonRelocatesToUnblockTightStudent_WithoutMutatingLiveDb));

        var studentA = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var studentB = new Student { TeacherId = "teacher-1", FirstName = "Elif", LastName = "Kaya" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.AddRange(studentA, studentB);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var ssA = new StudentSubject { StudentId = studentA.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1, IsActive = true };
        var ssB = new StudentSubject { StudentId = studentB.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1, IsActive = true };
        context.StudentSubjects.AddRange(ssA, ssB);

        // Öğretmen Pazartesi 09:00 - 12:00 çalışıyor, minimum mola 15 dk
        context.TeacherAvailabilities.Add(new TeacherAvailability
        {
            TeacherId = "teacher-1",
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(12, 0)
        });
        context.TeacherSettings.Add(new TeacherSetting
        {
            TeacherId = "teacher-1",
            DefaultDurationMinutes = 60,
            MinimumBreakMinutes = 15,
            MaxDailyTeachingMinutes = 240
        });

        // Öğrenci A Pazartesi 09:00-12:00 müsait; Öğrenci B YALNIZCA 09:00-10:00 müsait
        context.StudentAvailabilities.AddRange(
            new StudentAvailability { StudentId = studentA.Id, DayOfWeek = DayOfWeek.Monday, StartLocalTime = new TimeOnly(9, 0), EndLocalTime = new TimeOnly(12, 0) },
            new StudentAvailability { StudentId = studentB.Id, DayOfWeek = DayOfWeek.Monday, StartLocalTime = new TimeOnly(9, 0), EndLocalTime = new TimeOnly(10, 0) });

        // Öğrenci A'nın mevcut dersi Pazartesi 09:00-10:00'da
        var originalStartUtc = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
        var existingLessonA = Lesson.CreateFromStudentSubject(ssA, originalStartUtc);
        context.Lessons.Add(existingLessonA);
        await context.SaveChangesAsync();

        var orchestrator = CreateOrchestrator(context);

        // 1) Mevcut ders SABİT bırakılırsa yerinde kalır ve Öğrenci B (09:00-10:00) yerleşemez
        var fixedProposal = await orchestrator.GenerateProposalAsync("teacher-1", new AutoScheduleGenerateRequest(
            WeekStartDate: Mon,
            SelectedStudentSubjectIds: new[] { ssA.Id, ssB.Id },
            MovableLessonIds: Array.Empty<int>(),
            SlotStepMinutes: 15));

        Assert.False(fixedProposal.SolveResult.IsComplete);
        Assert.Single(fixedProposal.FixedLessons);
        Assert.Equal(new TimeOnly(9, 0), fixedProposal.FixedLessons[0].StartLocalTime);
        Assert.Empty(fixedProposal.MovedLessons);
        Assert.Single(fixedProposal.SolveResult.UnscheduledTasks);
        Assert.Equal(studentB.Id, fixedProposal.SolveResult.UnscheduledTasks[0].Task.StudentId);

        // 2) Mevcut ders DEĞİŞTİRİLEBİLİR seçilirse 10:15-11:15'e taşınır ve Öğrenci B 09:00-10:00'a yerleşir!
        var movableProposal = await orchestrator.GenerateProposalAsync("teacher-1", new AutoScheduleGenerateRequest(
            WeekStartDate: Mon,
            SelectedStudentSubjectIds: new[] { ssA.Id, ssB.Id },
            MovableLessonIds: new[] { existingLessonA.Id },
            SlotStepMinutes: 15));

        Assert.True(movableProposal.SolveResult.IsComplete);
        Assert.True(movableProposal.SolveResult.Validation.IsValid);
        Assert.Empty(movableProposal.FixedLessons);

        var moved = Assert.Single(movableProposal.MovedLessons);
        Assert.Equal(existingLessonA.Id, moved.ExistingLessonId);
        Assert.True(moved.TimeChanged);
        Assert.Equal(new TimeOnly(9, 0), moved.OriginalStartLocalTime);
        Assert.Equal(new TimeOnly(10, 15), moved.ProposedStartLocalTime);

        var placedB = Assert.Single(movableProposal.NewLessons);
        Assert.Equal(studentB.Id, placedB.StudentId);
        Assert.Equal(new TimeOnly(9, 0), placedB.StartLocalTime);

        // 3) Canlı veritabanındaki mevcut ders kesinlikle değişmemiş ve yeni ders eklenmemiş olmalı
        var liveLessons = await context.Lessons.AsNoTracking().ToListAsync();
        var singleLive = Assert.Single(liveLessons);
        Assert.Equal(originalStartUtc, singleLive.StartUtc);
    }

    [Fact]
    public async Task GenerateProposalAsync_AttendanceOrChargeLockedLesson_CannotBeMovedEvenIfRequestedAsMovable()
    {
        await using var context = CreateDbContext(nameof(GenerateProposalAsync_AttendanceOrChargeLockedLesson_CannotBeMovedEvenIfRequestedAsMovable));

        var studentA = new Student { TeacherId = "teacher-1", FirstName = "Mert", LastName = "Demir" };
        var studentB = new Student { TeacherId = "teacher-1", FirstName = "Zeynep", LastName = "Ak" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.AddRange(studentA, studentB);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var ssA = new StudentSubject { StudentId = studentA.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1, IsActive = true };
        var ssB = new StudentSubject { StudentId = studentB.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1, IsActive = true };
        context.StudentSubjects.AddRange(ssA, ssB);

        context.TeacherAvailabilities.Add(new TeacherAvailability
        {
            TeacherId = "teacher-1",
            DayOfWeek = DayOfWeek.Monday,
            StartLocalTime = new TimeOnly(9, 0),
            EndLocalTime = new TimeOnly(12, 0)
        });
        context.StudentAvailabilities.AddRange(
            new StudentAvailability { StudentId = studentA.Id, DayOfWeek = DayOfWeek.Monday, StartLocalTime = new TimeOnly(9, 0), EndLocalTime = new TimeOnly(12, 0) },
            new StudentAvailability { StudentId = studentB.Id, DayOfWeek = DayOfWeek.Monday, StartLocalTime = new TimeOnly(9, 0), EndLocalTime = new TimeOnly(10, 0) });

        var lockedLesson = Lesson.CreateFromStudentSubject(ssA, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(lockedLesson);
        await context.SaveChangesAsync();

        // Yoklama + tahakkuk oluşturulduğu için bu ders artık kilitlidir
        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lockedLesson.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });

        var orchestrator = CreateOrchestrator(context);

        var setup = await orchestrator.PrepareWeekSetupAsync("teacher-1", Mon);
        var setupLesson = Assert.Single(setup.ExistingLessons);
        Assert.True(setupLesson.IsLockedByFinanceOrAttendance);
        Assert.False(string.IsNullOrWhiteSpace(setupLesson.LockReason));

        // Movable istense bile kilitli ders sabit kalmalıdır (Kural 8, FR-093)
        var proposal = await orchestrator.GenerateProposalAsync("teacher-1", new AutoScheduleGenerateRequest(
            WeekStartDate: Mon,
            SelectedStudentSubjectIds: new[] { ssA.Id, ssB.Id },
            MovableLessonIds: new[] { lockedLesson.Id },
            SlotStepMinutes: 15));

        Assert.Single(proposal.FixedLessons);
        Assert.Equal(lockedLesson.Id, proposal.FixedLessons[0].ExistingLessonId);
        Assert.Equal(new TimeOnly(9, 0), proposal.FixedLessons[0].StartLocalTime);
        Assert.Empty(proposal.MovedLessons);
    }
}

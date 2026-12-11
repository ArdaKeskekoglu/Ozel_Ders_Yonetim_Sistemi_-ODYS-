using OzelDers.Web.Services.Scheduling;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.UnitTests;

public class WeeklyScheduleSolverTests
{
    private static readonly DateOnly Mon = new(2026, 12, 14);
    private static readonly DateOnly Tue = new(2026, 12, 15);
    private static readonly DateOnly Wed = new(2026, 12, 16);
    private static readonly DateOnly Thu = new(2026, 12, 17);
    private static readonly DateOnly Fri = new(2026, 12, 18);

    [Fact]
    public void Solve_PlacesAllSessionsConflictFree_AndPreservesFixedLesson()
    {
        // docs/06-otomatik-programlama.md örneği:
        // Öğretmen Pazartesi-Cuma 09:00-18:00.
        // Ayşe Salı/Perşembe gelemiyor, haftada 2 ders.
        // Mehmet her gün 13:00-18:00, haftada 2 ders.
        // Pazartesi 10:00-11:00 sabit ders (Ayşe Matematik) değişmemeli.
        var teacherWindows = new List<EffectiveTimeWindow>
        {
            new(Mon, new TimeOnly(9, 0), new TimeOnly(18, 0)),
            new(Tue, new TimeOnly(9, 0), new TimeOnly(18, 0)),
            new(Wed, new TimeOnly(9, 0), new TimeOnly(18, 0)),
            new(Thu, new TimeOnly(9, 0), new TimeOnly(18, 0)),
            new(Fri, new TimeOnly(9, 0), new TimeOnly(18, 0))
        };

        var studentWindows = new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>
        {
            [1] = new List<EffectiveTimeWindow>
            {
                new(Mon, new TimeOnly(9, 0), new TimeOnly(18, 0)),
                new(Wed, new TimeOnly(9, 0), new TimeOnly(18, 0)),
                new(Fri, new TimeOnly(9, 0), new TimeOnly(18, 0))
            },
            [2] = new List<EffectiveTimeWindow>
            {
                new(Mon, new TimeOnly(13, 0), new TimeOnly(18, 0)),
                new(Tue, new TimeOnly(13, 0), new TimeOnly(18, 0)),
                new(Wed, new TimeOnly(13, 0), new TimeOnly(18, 0)),
                new(Thu, new TimeOnly(13, 0), new TimeOnly(18, 0)),
                new(Fri, new TimeOnly(13, 0), new TimeOnly(18, 0))
            }
        };

        var demands = new List<StudentSubjectDemandInput>
        {
            new(101, 1, 10, "Ayşe Yılmaz", "Matematik", WeeklyTargetCount: 2, DefaultDurationMinutes: 60),
            new(201, 2, 10, "Mehmet Kaya", "Matematik", WeeklyTargetCount: 2, DefaultDurationMinutes: 60)
        };

        var fixedLessons = new List<ExistingWeekLessonInput>
        {
            new(501, 101, 1, 10, "Ayşe Yılmaz", "Matematik", Mon, new TimeOnly(10, 0), new TimeOnly(11, 0), ExistingLessonSchedulingMode.Fixed, false)
        };

        var context = new AutoScheduleContextInput(
            "teacher-1",
            Mon,
            MinimumBreakMinutes: 15,
            MaxDailyTeachingMinutes: 240,
            teacherWindows,
            studentWindows,
            demands,
            fixedLessons);

        var solver = new WeeklyScheduleSolver(new ScheduleRuleValidator());
        var result = solver.Solve(context);

        Assert.True(result.IsComplete);
        Assert.True(result.Validation.IsValid);
        Assert.Empty(result.UnscheduledTasks);
        // Toplam 4 ders: 1 sabit (501) + 1 yeni Ayşe + 2 yeni Mehmet
        Assert.Equal(4, result.ProposedSlots.Count);

        // Sabit ders yerinde kalmış olmalı
        var fixedSlot = Assert.Single(result.ProposedSlots, s => s.ExistingLessonId == 501);
        Assert.Equal(Mon, fixedSlot.Date);
        Assert.Equal(new TimeOnly(10, 0), fixedSlot.StartLocalTime);
        Assert.Equal(new TimeOnly(11, 0), fixedSlot.EndLocalTime);

        // Ayşe Salı veya Perşembe gününe hiç yerleşmemiş olmalı
        Assert.DoesNotContain(result.ProposedSlots, s => s.StudentId == 1 && (s.Date == Tue || s.Date == Thu));
    }

    [Fact]
    public void Solve_MrvAndBacktracking_SolvesTightSlotCompetitionWithoutDroppingTasks()
    {
        // Öğretmen yalnızca Pazartesi 09:00 - 11:30 müsait (15 dk mola -> en fazla 2 adet 60 dk ders sığar: 09:00-10:00 ve 10:15-11:15)
        // Öğrenci 1 (dar): yalnızca 09:00 - 10:00 müsait
        // Öğrenci 2 (geniş): 09:00 - 11:30 müsait
        // MRV önce Öğrenci 1'i 09:00-10:00'a, ardından Öğrenci 2'yi 10:15-11:15'e yerleştirmeli.
        var context = new AutoScheduleContextInput(
            "teacher-1",
            Mon,
            MinimumBreakMinutes: 15,
            MaxDailyTeachingMinutes: 180,
            TeacherWindows: new List<EffectiveTimeWindow>
            {
                new(Mon, new TimeOnly(9, 0), new TimeOnly(11, 30))
            },
            StudentWindowsByStudentId: new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>
            {
                [1] = new List<EffectiveTimeWindow> { new(Mon, new TimeOnly(9, 0), new TimeOnly(10, 0)) },
                [2] = new List<EffectiveTimeWindow> { new(Mon, new TimeOnly(9, 0), new TimeOnly(11, 30)) }
            },
            Demands: new List<StudentSubjectDemandInput>
            {
                new(201, 2, 10, "Geniş Öğrenci", "Matematik", 1, 60),
                new(101, 1, 10, "Dar Öğrenci", "Matematik", 1, 60)
            },
            ExistingLessons: Array.Empty<ExistingWeekLessonInput>());

        var solver = new WeeklyScheduleSolver(new ScheduleRuleValidator());
        var result = solver.Solve(context, new WeeklyScheduleSolveOptions(SlotStepMinutes: 15));

        Assert.True(result.IsComplete);
        Assert.Equal(2, result.ProposedSlots.Count);

        var tightSlot = Assert.Single(result.ProposedSlots, s => s.StudentId == 1);
        var wideSlot = Assert.Single(result.ProposedSlots, s => s.StudentId == 2);
        Assert.Equal(new TimeOnly(9, 0), tightSlot.StartLocalTime);
        Assert.Equal(new TimeOnly(10, 15), wideSlot.StartLocalTime);
    }

    [Fact]
    public void Solve_ReturnsPartialSolutionAndClearTurkishReasons_WhenSomeLessonsCannotBePlaced()
    {
        // Öğretmen Pazartesi 09:00-11:00 (günlük maks 60 dk!)
        // Öğrenci 1: Pazartesi 09:00-11:00 (2 ders istiyor -> 1'i yerleşir, 2.si günlük maks 60 dk yüzünden yerleşemez)
        // Öğrenci 2: Salı 10:00-12:00 (öğretmen Salı çalışmıyor -> ortak müsaitlik yok)
        var context = new AutoScheduleContextInput(
            "teacher-1",
            Mon,
            MinimumBreakMinutes: 15,
            MaxDailyTeachingMinutes: 60,
            TeacherWindows: new List<EffectiveTimeWindow>
            {
                new(Mon, new TimeOnly(9, 0), new TimeOnly(11, 0))
            },
            StudentWindowsByStudentId: new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>
            {
                [1] = new List<EffectiveTimeWindow> { new(Mon, new TimeOnly(9, 0), new TimeOnly(11, 0)) },
                [2] = new List<EffectiveTimeWindow> { new(Tue, new TimeOnly(10, 0), new TimeOnly(12, 0)) }
            },
            Demands: new List<StudentSubjectDemandInput>
            {
                new(101, 1, 10, "Ahmet Yılmaz", "Matematik", WeeklyTargetCount: 2, DefaultDurationMinutes: 60),
                new(201, 2, 10, "Zeynep Demir", "Fizik", WeeklyTargetCount: 1, DefaultDurationMinutes: 60)
            },
            ExistingLessons: Array.Empty<ExistingWeekLessonInput>());

        var solver = new WeeklyScheduleSolver(new ScheduleRuleValidator());
        var result = solver.Solve(context);

        Assert.False(result.IsComplete);
        Assert.True(result.Validation.IsValid);
        Assert.Single(result.ProposedSlots); // Ahmet'in 1 dersi yerleşti
        Assert.Equal(2, result.UnscheduledTasks.Count);

        var ahmetUnscheduled = Assert.Single(result.UnscheduledTasks, u => u.Task.StudentId == 1);
        Assert.Contains("günlük maksimum", ahmetUnscheduled.Reason, StringComparison.OrdinalIgnoreCase);

        var zeynepUnscheduled = Assert.Single(result.UnscheduledTasks, u => u.Task.StudentId == 2);
        Assert.Contains("ortak müsait", zeynepUnscheduled.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Solve_MinimizesIdleGapsWithinDay_WhenMultipleValidPlacementsExist()
    {
        // Sabit ders: Pazartesi 10:00-11:00.
        // Yeni 60 dk ders Pazartesi 09:00-18:00 arasında herhangi bir yere gelebilir;
        // 15 dk mola ile en az boşluk 11:15-12:15 (0 dk fazla boşluk) olur.
        var context = new AutoScheduleContextInput(
            "teacher-1",
            Mon,
            MinimumBreakMinutes: 15,
            MaxDailyTeachingMinutes: 240,
            TeacherWindows: new List<EffectiveTimeWindow>
            {
                new(Mon, new TimeOnly(9, 0), new TimeOnly(18, 0))
            },
            StudentWindowsByStudentId: new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>
            {
                [1] = new List<EffectiveTimeWindow> { new(Mon, new TimeOnly(9, 0), new TimeOnly(18, 0)) },
                [2] = new List<EffectiveTimeWindow> { new(Mon, new TimeOnly(9, 0), new TimeOnly(18, 0)) }
            },
            Demands: new List<StudentSubjectDemandInput>
            {
                new(201, 2, 10, "Elif Kaya", "Matematik", 1, 60)
            },
            ExistingLessons: new List<ExistingWeekLessonInput>
            {
                new(501, 101, 1, 10, "Ahmet Yılmaz", "Matematik", Mon, new TimeOnly(10, 0), new TimeOnly(11, 0), ExistingLessonSchedulingMode.Fixed, false)
            });

        var solver = new WeeklyScheduleSolver(new ScheduleRuleValidator());
        var result = solver.Solve(context, new WeeklyScheduleSolveOptions(SlotStepMinutes: 15));

        Assert.True(result.IsComplete);
        Assert.Equal(0, result.SoftScore.TotalIdleGapMinutes);
        var placedNew = Assert.Single(result.ProposedSlots, s => !s.IsFixed);
        Assert.Equal(new TimeOnly(11, 15), placedNew.StartLocalTime);
    }
}

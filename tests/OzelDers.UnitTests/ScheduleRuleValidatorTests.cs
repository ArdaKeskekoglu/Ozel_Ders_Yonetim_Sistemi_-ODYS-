using OzelDers.Web.Services.Scheduling;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.UnitTests;

public class ScheduleRuleValidatorTests
{
    private static readonly DateOnly WeekStart = new(2026, 12, 14); // Pazartesi
    private static readonly DateOnly Monday = new(2026, 12, 14);
    private static readonly DateOnly Tuesday = new(2026, 12, 15);
    private static readonly DateOnly NextMonday = new(2026, 12, 21);

    private static AutoScheduleContextInput CreateBaseContext(
        int minBreakMinutes = 15,
        int maxDailyTeachingMinutes = 180,
        IReadOnlyList<ExistingWeekLessonInput>? existingLessons = null)
    {
        return new AutoScheduleContextInput(
            TeacherId: "teacher-1",
            WeekStartDate: WeekStart,
            MinimumBreakMinutes: minBreakMinutes,
            MaxDailyTeachingMinutes: maxDailyTeachingMinutes,
            TeacherWindows: new List<EffectiveTimeWindow>
            {
                new(Monday, new TimeOnly(9, 0), new TimeOnly(18, 0)),
                new(Tuesday, new TimeOnly(9, 0), new TimeOnly(18, 0))
            },
            StudentWindowsByStudentId: new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>
            {
                [1] = new List<EffectiveTimeWindow>
                {
                    new(Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
                    new(Tuesday, new TimeOnly(13, 0), new TimeOnly(18, 0))
                },
                [2] = new List<EffectiveTimeWindow>
                {
                    new(Monday, new TimeOnly(10, 0), new TimeOnly(18, 0)),
                    new(Tuesday, new TimeOnly(10, 0), new TimeOnly(18, 0))
                }
            },
            Demands: new List<StudentSubjectDemandInput>
            {
                // Öğrenci 1 -> Matematik (2 × 60 dk) ve Geometri (1 × 60 dk)
                new(StudentSubjectId: 101, StudentId: 1, SubjectId: 10, StudentFullName: "Ahmet Yılmaz", SubjectName: "Matematik", WeeklyTargetCount: 2, DefaultDurationMinutes: 60),
                new(StudentSubjectId: 102, StudentId: 1, SubjectId: 11, StudentFullName: "Ahmet Yılmaz", SubjectName: "Geometri", WeeklyTargetCount: 1, DefaultDurationMinutes: 60),
                // Öğrenci 2 -> Matematik (1 × 60 dk)
                new(StudentSubjectId: 201, StudentId: 2, SubjectId: 10, StudentFullName: "Elif Kaya", SubjectName: "Matematik", WeeklyTargetCount: 1, DefaultDurationMinutes: 60)
            },
            ExistingLessons: existingLessons ?? Array.Empty<ExistingWeekLessonInput>());
    }

    [Fact]
    public void BuildSchedulingTasks_PreservesSeparateSessionsPerStudentSubject_AndSeparatesMovableFromFixed()
    {
        var existing = new List<ExistingWeekLessonInput>
        {
            // Öğrenci 1 Matematik için 1 sabit ders zaten haftada var -> kalan 1 yeni görev üretilmeli
            new(501, 101, 1, 10, "Ahmet Yılmaz", "Matematik", Monday, new TimeOnly(10, 0), new TimeOnly(11, 0), ExistingLessonSchedulingMode.Fixed, false),
            // Öğrenci 2 Matematik için 1 taşınabilir ders var -> yeni görev üretilmez, taşınabilir görev üretilir
            new(502, 201, 2, 10, "Elif Kaya", "Matematik", Monday, new TimeOnly(13, 0), new TimeOnly(14, 0), ExistingLessonSchedulingMode.Movable, false)
        };

        var context = CreateBaseContext(existingLessons: existing);
        var validator = new ScheduleRuleValidator();

        var tasks = validator.BuildSchedulingTasks(context);

        // Toplam: 1 taşınabilir (502) + 1 yeni (101) + 1 yeni (102) = 3 görev
        Assert.Equal(3, tasks.Count);
        Assert.Single(tasks, t => t.IsMoveExisting && t.ExistingLessonId == 502 && t.StudentSubjectId == 201);
        Assert.Single(tasks, t => !t.IsMoveExisting && t.StudentSubjectId == 101 && t.DurationMinutes == 60);
        Assert.Single(tasks, t => !t.IsMoveExisting && t.StudentSubjectId == 102 && t.DurationMinutes == 60);
    }

    [Fact]
    public void ValidatePlan_ValidNonOverlappingPlanRespectingBreakAndAvailability_Succeeds()
    {
        var context = CreateBaseContext(minBreakMinutes: 15, maxDailyTeachingMinutes: 180);
        var validator = new ScheduleRuleValidator();

        var plan = new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(9, 0), new TimeOnly(10, 0)),
            new(201, 2, 10, Monday, new TimeOnly(10, 15), new TimeOnly(11, 15)), // 15 dk mola tam sağlanıyor
            new(102, 1, 11, Tuesday, new TimeOnly(13, 0), new TimeOnly(14, 0))
        };

        var result = validator.ValidatePlan(context, plan);
        Assert.True(result.IsValid);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public void ValidatePlan_RejectsOutsideWeek_OutsideAvailability_Overlap_BreakViolation_AndMaxDailyLimit()
    {
        var context = CreateBaseContext(minBreakMinutes: 15, maxDailyTeachingMinutes: 120);
        var validator = new ScheduleRuleValidator();

        // 1) Hafta dışı tarih (FR-085)
        var outsideWeek = validator.ValidatePlan(context, new List<ProposedLessonSlot>
        {
            new(101, 1, 10, NextMonday, new TimeOnly(10, 0), new TimeOnly(11, 0))
        });
        Assert.False(outsideWeek.IsValid);
        Assert.Contains(outsideWeek.Violations, v => v.Code == ScheduleViolationCode.OutsideTargetWeek);

        // 2) Öğrenci müsaitliği dışı (Salı 10:00 — Öğrenci 1 Salı 13:00'ten sonra müsait)
        var outsideStudent = validator.ValidatePlan(context, new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Tuesday, new TimeOnly(10, 0), new TimeOnly(11, 0))
        });
        Assert.False(outsideStudent.IsValid);
        Assert.Contains(outsideStudent.Violations, v => v.Code == ScheduleViolationCode.OutsideStudentAvailability);

        // 3) Öğretmen çakışması (10:00-11:00 ve 10:30-11:30)
        var overlap = validator.ValidatePlan(context, new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(10, 0), new TimeOnly(11, 0)),
            new(201, 2, 10, Monday, new TimeOnly(10, 30), new TimeOnly(11, 30))
        });
        Assert.False(overlap.IsValid);
        Assert.Contains(overlap.Violations, v => v.Code == ScheduleViolationCode.TeacherTimeOverlap);

        // 4) Minimum mola ihlali (10:00-11:00 ve 11:10-12:10 -> 10 dk < 15 dk)
        var breakViolation = validator.ValidatePlan(context, new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(10, 0), new TimeOnly(11, 0)),
            new(201, 2, 10, Monday, new TimeOnly(11, 10), new TimeOnly(12, 10))
        });
        Assert.False(breakViolation.IsValid);
        Assert.Contains(breakViolation.Violations, v => v.Code == ScheduleViolationCode.MinimumBreakViolated);

        // 5) Günlük maksimum ders süresi aşımı (3 × 60 dk = 180 dk > 120 dk)
        var maxDailyExceeded = validator.ValidatePlan(context, new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(9, 0), new TimeOnly(10, 0)),
            new(201, 2, 10, Monday, new TimeOnly(10, 15), new TimeOnly(11, 15)),
            new(102, 1, 11, Monday, new TimeOnly(11, 30), new TimeOnly(12, 30))
        });
        Assert.False(maxDailyExceeded.IsValid);
        Assert.Contains(maxDailyExceeded.Violations, v => v.Code == ScheduleViolationCode.MaxDailyTeachingMinutesExceeded);
    }

    [Fact]
    public void ValidatePlan_RejectsMovingFixedOrLockedLesson_AndRejectsDuplicatingMovableLesson()
    {
        var existing = new List<ExistingWeekLessonInput>
        {
            new(501, 101, 1, 10, "Ahmet Yılmaz", "Matematik", Monday, new TimeOnly(10, 0), new TimeOnly(11, 0), ExistingLessonSchedulingMode.Fixed, false),
            new(502, 201, 2, 10, "Elif Kaya", "Matematik", Monday, new TimeOnly(13, 0), new TimeOnly(14, 0), ExistingLessonSchedulingMode.Movable, IsLockedByFinanceOrAttendance: true),
            new(503, 102, 1, 11, "Ahmet Yılmaz", "Geometri", Tuesday, new TimeOnly(14, 0), new TimeOnly(15, 0), ExistingLessonSchedulingMode.Movable, false)
        };

        var context = CreateBaseContext(existingLessons: existing);
        var validator = new ScheduleRuleValidator();

        // Sabit ders 501 taşınmaya çalışılıyor, kilitli ders 502 eksik, taşınabilir ders 503 çoğaltılmış
        var invalidPlan = new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(11, 30), new TimeOnly(12, 30), ExistingLessonId: 501, IsFixed: true),
            new(102, 1, 11, Tuesday, new TimeOnly(14, 0), new TimeOnly(15, 0), ExistingLessonId: 503),
            new(102, 1, 11, Tuesday, new TimeOnly(15, 30), new TimeOnly(16, 30), ExistingLessonId: 503)
        };

        var result = validator.ValidatePlan(context, invalidPlan);
        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Code == ScheduleViolationCode.FixedOrLockedLessonModified && v.ExistingLessonId == 501);
        Assert.Contains(result.Violations, v => v.Code == ScheduleViolationCode.FixedOrLockedLessonMissing && v.ExistingLessonId == 502);
        Assert.Contains(result.Violations, v => v.Code == ScheduleViolationCode.MovableLessonDuplicated && v.ExistingLessonId == 503);
    }

    [Fact]
    public void ComputeSoftScore_PrefersCompactScheduleWithFewerIdleGaps()
    {
        var context = CreateBaseContext(minBreakMinutes: 15, maxDailyTeachingMinutes: 300);
        var validator = new ScheduleRuleValidator();

        // Sıkışık (boşluksuz) plan: 09:00-10:00 ve 10:15-11:15 (fazla boşluk = 0 dk)
        var compactPlan = new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(9, 0), new TimeOnly(10, 0)),
            new(201, 2, 10, Monday, new TimeOnly(10, 15), new TimeOnly(11, 15))
        };

        // Dağınık plan: 09:00-10:00 ve 15:00-16:00 (arada 300 dk - 15 dk = 285 dk gereksiz boşluk)
        var gappyPlan = new List<ProposedLessonSlot>
        {
            new(101, 1, 10, Monday, new TimeOnly(9, 0), new TimeOnly(10, 0)),
            new(201, 2, 10, Monday, new TimeOnly(15, 0), new TimeOnly(16, 0))
        };

        var compactScore = validator.ComputeSoftScore(context, compactPlan);
        var gappyScore = validator.ComputeSoftScore(context, gappyPlan);

        Assert.Equal(0, compactScore.TotalIdleGapMinutes);
        Assert.Equal(285, gappyScore.TotalIdleGapMinutes);
        Assert.True(compactScore.TotalScore > gappyScore.TotalScore);
    }
}

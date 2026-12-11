using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Scheduling;

/// <summary>
/// Otomatik programlama hazırlık ekranında seçilebilen tek bir aktif öğrenci–ders türü hedefi (FR-086, FR-087).
/// </summary>
public sealed record SelectableStudentSubjectDemandItem(
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    string StudentFullName,
    string SubjectName,
    int WeeklyTargetCount,
    int DefaultDurationMinutes,
    bool HasStudentAvailability);

/// <summary>
/// Seçilen haftadaki mevcut bir dersin sabit/değiştirilebilir durum özeti (FR-092..FR-094).
/// </summary>
public sealed record SelectableExistingLessonItem(
    int LessonId,
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    string StudentFullName,
    string SubjectName,
    DateOnly Date,
    TimeOnly StartLocalTime,
    TimeOnly EndLocalTime,
    bool IsLockedByFinanceOrAttendance,
    string? LockReason,
    ExistingLessonSchedulingMode DefaultMode);

/// <summary>
/// Seçilen hafta için öğretmene sunulan otomatik programlama hazırlık özeti (Faz 36–37).
/// </summary>
public sealed record AutoScheduleWeekSetupViewModel(
    DateOnly WeekStartDate,
    DateOnly WeekEndDate,
    int MinimumBreakMinutes,
    int MaxDailyTeachingMinutes,
    bool HasTeacherAvailability,
    IReadOnlyList<SelectableStudentSubjectDemandItem> Demands,
    IReadOnlyList<SelectableExistingLessonItem> ExistingLessons);

/// <summary>
/// Öğretmenin seçtiği hafta, dahil edilecek StudentSubject hedefleri ve sabit/değiştirilebilir ders tercihleri.
/// </summary>
public sealed record AutoScheduleGenerateRequest(
    DateOnly WeekStartDate,
    IReadOnlyCollection<int>? SelectedStudentSubjectIds = null,
    IReadOnlyCollection<int>? MovableLessonIds = null,
    int SlotStepMinutes = 30,
    int VariantIndex = 0);

/// <summary>
/// Değiştirilebilir bir mevcut dersin önceki ve önerilen yeni zamanı (docs/06-otomatik-programlama.md).
/// </summary>
public sealed record MovedLessonComparison(
    int ExistingLessonId,
    int StudentSubjectId,
    string StudentFullName,
    string SubjectName,
    DateOnly OriginalDate,
    TimeOnly OriginalStartLocalTime,
    TimeOnly OriginalEndLocalTime,
    DateOnly ProposedDate,
    TimeOnly ProposedStartLocalTime,
    TimeOnly ProposedEndLocalTime)
{
    public bool TimeChanged =>
        OriginalDate != ProposedDate ||
        OriginalStartLocalTime != ProposedStartLocalTime ||
        OriginalEndLocalTime != ProposedEndLocalTime;
}

/// <summary>
/// Gerçek veritabanı verileriyle üretilmiş, canlı takvimi değiştirmeyen otomatik program öneri paketi (Faz 36).
/// </summary>
public sealed record AutoScheduleProposalResult(
    DateOnly WeekStartDate,
    DateOnly WeekEndDate,
    string InputFingerprint,
    AutoScheduleContextInput Context,
    WeeklyScheduleSolveResult SolveResult,
    IReadOnlyList<MovedLessonComparison> MovedLessons,
    IReadOnlyList<ProposedLessonSlot> NewLessons,
    IReadOnlyList<ProposedLessonSlot> FixedLessons);

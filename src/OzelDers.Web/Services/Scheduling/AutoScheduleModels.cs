using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Scheduling;

public enum ExistingLessonSchedulingMode
{
    Fixed = 0,
    Movable = 1
}

public enum ScheduleViolationCode
{
    OutsideTargetWeek = 1,
    InvalidDurationOrTimeRange = 2,
    OutsideTeacherAvailability = 3,
    OutsideStudentAvailability = 4,
    TeacherTimeOverlap = 5,
    StudentTimeOverlap = 6,
    MinimumBreakViolated = 7,
    MaxDailyTeachingMinutesExceeded = 8,
    FixedOrLockedLessonModified = 9,
    FixedOrLockedLessonMissing = 10,
    MovableLessonDuplicated = 11,
    InvalidStudentSubjectLink = 12
}

public sealed record ScheduleConstraintViolation(
    ScheduleViolationCode Code,
    string Message,
    int? StudentId = null,
    int? StudentSubjectId = null,
    int? ExistingLessonId = null,
    DateOnly? Date = null);

/// <summary>
/// Bir öğrencinin tek bir ders türü (StudentSubject) için haftalık hedef dersi (FR-086, FR-087).
/// </summary>
public sealed record StudentSubjectDemandInput(
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    string StudentFullName,
    string SubjectName,
    int WeeklyTargetCount,
    int DefaultDurationMinutes);

/// <summary>
/// Hedef haftada halihazırda bulunan bir ders oturumu (sabit, kilitli veya taşınabilir).
/// </summary>
public sealed record ExistingWeekLessonInput(
    int LessonId,
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    string StudentFullName,
    string SubjectName,
    DateOnly Date,
    TimeOnly StartLocalTime,
    TimeOnly EndLocalTime,
    ExistingLessonSchedulingMode Mode,
    bool IsLockedByFinanceOrAttendance)
{
    public bool IsEffectivelyFixed => Mode == ExistingLessonSchedulingMode.Fixed || IsLockedByFinanceOrAttendance;

    public int DurationMinutes => (int)(EndLocalTime.ToTimeSpan() - StartLocalTime.ToTimeSpan()).TotalMinutes;
}

/// <summary>
/// Algoritmanın tek bir ders oturumu olarak yerleştireceği görev (yeni talep veya taşınabilir mevcut ders).
/// Her görev yalnızca tek bir StudentSubjectId'ye bağlıdır (FR-087).
/// </summary>
public sealed record LessonDemandTask(
    string TaskKey,
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    string StudentFullName,
    string SubjectName,
    int DurationMinutes,
    int? ExistingLessonId = null,
    DateOnly? OriginalDate = null,
    TimeOnly? OriginalStartLocalTime = null,
    TimeOnly? OriginalEndLocalTime = null)
{
    public bool IsMoveExisting => ExistingLessonId.HasValue;
}

/// <summary>
/// Bir ders oturumunun önerilen (veya mevcut sabit) yerel zaman yerleşimi.
/// </summary>
public sealed record ProposedLessonSlot(
    int StudentSubjectId,
    int StudentId,
    int SubjectId,
    DateOnly Date,
    TimeOnly StartLocalTime,
    TimeOnly EndLocalTime,
    int? ExistingLessonId = null,
    bool IsFixed = false)
{
    public int DurationMinutes => (int)(EndLocalTime.ToTimeSpan() - StartLocalTime.ToTimeSpan()).TotalMinutes;
}

/// <summary>
/// Tek haftalık otomatik programlama girdi paketi (docs/06-otomatik-programlama.md).
/// </summary>
public sealed record AutoScheduleContextInput(
    string TeacherId,
    DateOnly WeekStartDate,
    int MinimumBreakMinutes,
    int MaxDailyTeachingMinutes,
    IReadOnlyList<EffectiveTimeWindow> TeacherWindows,
    IReadOnlyDictionary<int, IReadOnlyList<EffectiveTimeWindow>> StudentWindowsByStudentId,
    IReadOnlyList<StudentSubjectDemandInput> Demands,
    IReadOnlyList<ExistingWeekLessonInput> ExistingLessons)
{
    public DateOnly WeekEndDate => WeekStartDate.AddDays(6);
}

public sealed record ScheduleValidationResult(
    bool IsValid,
    IReadOnlyList<ScheduleConstraintViolation> Violations);

/// <summary>
/// Yumuşak kısıt puanlaması: düşük boşluk ve dengeli dağılım daha yüksek toplam puan üretir (FR-095).
/// </summary>
public sealed record ScheduleSoftScore(
    int TotalScore,
    int TotalIdleGapMinutes,
    int ActiveTeachingDays,
    int MaxDailySpreadMinutes);

/// <summary>
/// Algoritma tarafından yerleştirilemeyen tek bir ders görevi ve anlaşılır nedeni (FR-100, Faz 35).
/// </summary>
public sealed record UnscheduledTaskReport(
    LessonDemandTask Task,
    string Reason);

/// <summary>
/// Tek haftalık çözücü ayarları (slot adımı, alternatif varyant indeksi ve güvenli arama üst sınırı).
/// </summary>
public sealed record WeeklyScheduleSolveOptions(
    int SlotStepMinutes = 30,
    int VariantIndex = 0,
    int MaxSearchNodes = 2500);

/// <summary>
/// Tek haftalık otomatik programlama çıktısı (Faz 35).
/// </summary>
public sealed record WeeklyScheduleSolveResult(
    DateOnly WeekStartDate,
    IReadOnlyList<ProposedLessonSlot> ProposedSlots,
    IReadOnlyList<UnscheduledTaskReport> UnscheduledTasks,
    ScheduleSoftScore SoftScore,
    ScheduleValidationResult Validation,
    int ExploredSearchNodes)
{
    public bool IsComplete => UnscheduledTasks.Count == 0 && Validation.IsValid;
}

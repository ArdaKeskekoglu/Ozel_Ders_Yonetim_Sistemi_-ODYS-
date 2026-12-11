using System.ComponentModel.DataAnnotations;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services.Scheduling;

namespace OzelDers.Web.ViewModels.AutoSchedule;

public class GenerateScheduleDraftInputViewModel
{
    [Required]
    public DateOnly WeekStartDate { get; set; }

    public List<int> SelectedStudentSubjectIds { get; set; } = new();

    public List<int> MovableLessonIds { get; set; } = new();

    [Range(15, 60)]
    public int SlotStepMinutes { get; set; } = 30;
}

public class ScheduleDraftSummaryItemViewModel
{
    public int DraftId { get; init; }

    public DateOnly WeekStartDate { get; init; }

    public DateOnly WeekEndDate => WeekStartDate.AddDays(6);

    public ScheduleDraftStatus Status { get; init; }

    public int Version { get; init; }

    public int VariantIndex { get; init; }

    public int TotalLessonsCount { get; init; }

    public int NewLessonsCount { get; init; }

    public int MovedLessonsCount { get; init; }

    public int UnscheduledCount { get; init; }

    public DateTime CreatedAtLocal { get; init; }

    public string StatusText =>
        Status switch
        {
            ScheduleDraftStatus.Draft => "Taslak",
            ScheduleDraftStatus.Validated => "Doğrulandı",
            ScheduleDraftStatus.Approved => "Onaylandı",
            ScheduleDraftStatus.Discarded => "Reddedildi",
            ScheduleDraftStatus.Stale => "Güncelliğini Yitirdi",
            _ => Status.ToString()
        };

    public string StatusBadgeCssClass =>
        Status switch
        {
            ScheduleDraftStatus.Approved => "bg-success-subtle text-success-emphasis",
            ScheduleDraftStatus.Discarded => "bg-secondary-subtle text-secondary-emphasis",
            ScheduleDraftStatus.Stale => "bg-danger-subtle text-danger-emphasis",
            _ => "bg-primary-subtle text-primary-emphasis"
        };
}

public class AutoScheduleIndexPageViewModel
{
    public required AutoScheduleWeekSetupViewModel Setup { get; init; }

    public IReadOnlyList<ScheduleDraftSummaryItemViewModel> RecentDrafts { get; init; } =
        Array.Empty<ScheduleDraftSummaryItemViewModel>();
}

public class DraftUnscheduledItemViewModel
{
    public int StudentSubjectId { get; init; }

    public string StudentFullName { get; init; } = string.Empty;

    public string SubjectName { get; init; } = string.Empty;

    public int DurationMinutes { get; init; }

    public string Reason { get; init; } = string.Empty;
}

public class DraftLessonPreviewItemViewModel
{
    public int DraftLessonId { get; init; }

    public int? ExistingLessonId { get; init; }

    public int StudentSubjectId { get; init; }

    public required string StudentFullName { get; init; }

    public required string SubjectName { get; init; }

    public DateOnly Date { get; init; }

    public TimeOnly StartLocalTime { get; init; }

    public TimeOnly EndLocalTime { get; init; }

    public DateOnly? OriginalDate { get; init; }

    public TimeOnly? OriginalStartLocalTime { get; init; }

    public TimeOnly? OriginalEndLocalTime { get; init; }

    public ScheduleDraftLessonAction Action { get; init; }

    public string ValidationStatus { get; init; } = "Valid";

    public string TimeRangeText => $"{StartLocalTime:HH\\:mm} – {EndLocalTime:HH\\:mm}";

    public string? OriginalTimeText =>
        OriginalDate.HasValue && OriginalStartLocalTime.HasValue && OriginalEndLocalTime.HasValue
            ? $"{OriginalDate.Value:dd.MM.yyyy} {OriginalStartLocalTime.Value:HH\\:mm}–{OriginalEndLocalTime.Value:HH\\:mm}"
            : null;

    public bool TimeChanged =>
        Action == ScheduleDraftLessonAction.Move &&
        OriginalDate.HasValue &&
        (OriginalDate.Value != Date || OriginalStartLocalTime != StartLocalTime || OriginalEndLocalTime != EndLocalTime);

    public string ActionBadgeText =>
        Action switch
        {
            ScheduleDraftLessonAction.KeepFixed => "Sabit",
            ScheduleDraftLessonAction.Move => TimeChanged ? "Taşındı" : "Korundu",
            ScheduleDraftLessonAction.New => "Yeni Öneri",
            _ => Action.ToString()
        };

    public string ActionBadgeCssClass =>
        Action switch
        {
            ScheduleDraftLessonAction.KeepFixed => "bg-secondary-subtle text-secondary-emphasis",
            ScheduleDraftLessonAction.Move => TimeChanged ? "bg-warning-subtle text-warning-emphasis" : "bg-info-subtle text-info-emphasis",
            ScheduleDraftLessonAction.New => "bg-success-subtle text-success-emphasis",
            _ => "bg-light text-dark"
        };
}

public class DraftDayColumnViewModel
{
    public DateOnly Date { get; init; }

    public required string DayName { get; init; }

    public IReadOnlyList<DraftLessonPreviewItemViewModel> Lessons { get; init; } =
        Array.Empty<DraftLessonPreviewItemViewModel>();
}

public class ScheduleDraftPreviewViewModel
{
    public int DraftId { get; init; }

    public DateOnly WeekStartDate { get; init; }

    public DateOnly WeekEndDate => WeekStartDate.AddDays(6);

    public ScheduleDraftStatus Status { get; init; }

    public int Version { get; init; }

    public int VariantIndex { get; init; }

    public int SoftScore { get; init; }

    public int TotalIdleGapMinutes { get; init; }

    public DateTime CreatedAtLocal { get; init; }

    public DateTime? ApprovedAtLocal { get; init; }

    public int FixedCount { get; init; }

    public int MovedCount { get; init; }

    public int NewCount { get; init; }

    public IReadOnlyList<DraftDayColumnViewModel> Days { get; init; } =
        Array.Empty<DraftDayColumnViewModel>();

    public IReadOnlyList<DraftUnscheduledItemViewModel> UnscheduledItems { get; init; } =
        Array.Empty<DraftUnscheduledItemViewModel>();

    public bool CanModify => Status == ScheduleDraftStatus.Draft || Status == ScheduleDraftStatus.Validated;
}

public class UpdateDraftLessonTimeInputViewModel
{
    [Required]
    public int DraftId { get; set; }

    [Required]
    public int DraftLessonId { get; set; }

    [Required(ErrorMessage = "Lütfen tarih seçiniz.")]
    public DateOnly NewDate { get; set; }

    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    public TimeOnly NewStartLocalTime { get; set; }
}

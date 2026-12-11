using System.ComponentModel.DataAnnotations;

namespace OzelDers.Web.ViewModels.Availability;

public class StudentAvailabilitySlotItemViewModel
{
    public int Id { get; init; }

    public int StudentId { get; init; }

    public DayOfWeek DayOfWeek { get; init; }

    public TimeOnly StartLocalTime { get; init; }

    public TimeOnly EndLocalTime { get; init; }

    public int DurationMinutes => (int)(EndLocalTime.ToTimeSpan() - StartLocalTime.ToTimeSpan()).TotalMinutes;

    public string TimeRangeText => $"{StartLocalTime:HH\\:mm} – {EndLocalTime:HH\\:mm}";
}

public class StudentDayAvailabilityGroupViewModel
{
    public DayOfWeek DayOfWeek { get; init; }

    public required string DayName { get; init; }

    public IReadOnlyList<StudentAvailabilitySlotItemViewModel> Slots { get; init; } =
        Array.Empty<StudentAvailabilitySlotItemViewModel>();

    public bool HasAvailability => Slots.Count > 0;

    public int TotalMinutes => Slots.Sum(s => s.DurationMinutes);
}

public class AddStudentAvailabilitySlotInputViewModel
{
    [Required]
    public int StudentId { get; set; }

    [Required(ErrorMessage = "Lütfen gün seçiniz.")]
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Monday;

    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    public TimeOnly StartLocalTime { get; set; } = new(16, 0);

    [Required(ErrorMessage = "Bitiş saati zorunludur.")]
    public TimeOnly EndLocalTime { get; set; } = new(19, 0);
}

public class UpdateStudentAvailabilitySlotInputViewModel
{
    [Required]
    public int SlotId { get; set; }

    [Required]
    public int StudentId { get; set; }

    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    public TimeOnly StartLocalTime { get; set; }

    [Required(ErrorMessage = "Bitiş saati zorunludur.")]
    public TimeOnly EndLocalTime { get; set; }
}

public class AddStudentAvailabilityExceptionInputViewModel
{
    [Required]
    public int StudentId { get; set; }

    [Required(ErrorMessage = "Lütfen istisna tarihini seçiniz.")]
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// False: belirtilen tarih/saatte öğrenci müsait değil; True: o tarih için ek müsait saat aralığı.
    /// </summary>
    public bool IsAvailable { get; set; }

    public TimeOnly? StartLocalTime { get; set; }

    public TimeOnly? EndLocalTime { get; set; }

    [StringLength(300, ErrorMessage = "Açıklama en fazla 300 karakter olabilir.")]
    public string? Reason { get; set; }
}

public sealed record EffectiveTimeWindow(
    DateOnly Date,
    TimeOnly StartLocalTime,
    TimeOnly EndLocalTime)
{
    public int DurationMinutes => (int)(EndLocalTime.ToTimeSpan() - StartLocalTime.ToTimeSpan()).TotalMinutes;
}

public class StudentAvailabilityPageViewModel
{
    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public bool IsArchived { get; init; }

    public IReadOnlyList<StudentDayAvailabilityGroupViewModel> Days { get; init; } =
        Array.Empty<StudentDayAvailabilityGroupViewModel>();

    public IReadOnlyList<TeacherAvailabilityExceptionItemViewModel> Exceptions { get; init; } =
        Array.Empty<TeacherAvailabilityExceptionItemViewModel>();

    public AddStudentAvailabilitySlotInputViewModel NewSlot { get; init; } = new();

    public AddStudentAvailabilityExceptionInputViewModel NewException { get; init; } = new();

    public int AvailableDayCount => Days.Count(d => d.HasAvailability);

    public int TotalWeeklyMinutes => Days.Sum(d => d.TotalMinutes);
}

using System.ComponentModel.DataAnnotations;

namespace OzelDers.Web.ViewModels.Availability;

public class TeacherAvailabilitySlotItemViewModel
{
    public int Id { get; init; }

    public DayOfWeek DayOfWeek { get; init; }

    public TimeOnly StartLocalTime { get; init; }

    public TimeOnly EndLocalTime { get; init; }

    public int DurationMinutes => (int)(EndLocalTime.ToTimeSpan() - StartLocalTime.ToTimeSpan()).TotalMinutes;

    public string TimeRangeText => $"{StartLocalTime:HH\\:mm} – {EndLocalTime:HH\\:mm}";
}

public class TeacherDayAvailabilityGroupViewModel
{
    public DayOfWeek DayOfWeek { get; init; }

    public required string DayName { get; init; }

    public IReadOnlyList<TeacherAvailabilitySlotItemViewModel> Slots { get; init; } =
        Array.Empty<TeacherAvailabilitySlotItemViewModel>();

    public bool IsWorkingDay => Slots.Count > 0;

    public int TotalMinutes => Slots.Sum(s => s.DurationMinutes);
}

public class TeacherAvailabilityExceptionItemViewModel
{
    public int Id { get; init; }

    public DateOnly Date { get; init; }

    public bool IsAvailable { get; init; }

    public TimeOnly? StartLocalTime { get; init; }

    public TimeOnly? EndLocalTime { get; init; }

    public string? Reason { get; init; }

    public bool IsFullDay => !StartLocalTime.HasValue && !EndLocalTime.HasValue;

    public string StatusText => IsAvailable ? "Özel Çalışma Saati" : (IsFullDay ? "Tüm Gün İzinli" : "Kısmi Kapalı");

    public string TimeRangeText =>
        StartLocalTime.HasValue && EndLocalTime.HasValue
            ? $"{StartLocalTime.Value:HH\\:mm} – {EndLocalTime.Value:HH\\:mm}"
            : "Tüm gün";
}

public class AddTeacherAvailabilitySlotInputViewModel
{
    [Required(ErrorMessage = "Lütfen gün seçiniz.")]
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Monday;

    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    public TimeOnly StartLocalTime { get; set; } = new(9, 0);

    [Required(ErrorMessage = "Bitiş saati zorunludur.")]
    public TimeOnly EndLocalTime { get; set; } = new(17, 0);
}

public class UpdateTeacherSettingsInputViewModel
{
    [Display(Name = "Varsayılan Ders Süresi (dk)")]
    [Range(15, 240, ErrorMessage = "Varsayılan ders süresi 15 ile 240 dakika arasında olmalıdır.")]
    public int DefaultDurationMinutes { get; set; } = 60;

    [Display(Name = "Dersler Arası Minimum Mola (dk)")]
    [Range(0, 120, ErrorMessage = "Minimum mola süresi 0 ile 120 dakika arasında olmalıdır.")]
    public int MinimumBreakMinutes { get; set; } = 15;

    [Display(Name = "Günlük Maksimum Ders Süresi (dk)")]
    [Range(30, 720, ErrorMessage = "Günlük maksimum ders süresi 30 ile 720 dakika arasında olmalıdır.")]
    public int MaxDailyTeachingMinutes { get; set; } = 360;

    [Display(Name = "Bildirimler Etkin")]
    public bool NotificationsEnabled { get; set; } = true;
}

public class AddTeacherAvailabilityExceptionInputViewModel
{
    [Required(ErrorMessage = "Lütfen istisna tarihini seçiniz.")]
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// False: izinli / çalışmak istemediği gün veya saat; True: özel çalışma saati.
    /// </summary>
    public bool IsAvailable { get; set; }

    public TimeOnly? StartLocalTime { get; set; }

    public TimeOnly? EndLocalTime { get; set; }

    [StringLength(300, ErrorMessage = "Açıklama en fazla 300 karakter olabilir.")]
    public string? Reason { get; set; }
}

public class TeacherAvailabilityPageViewModel
{
    public IReadOnlyList<TeacherDayAvailabilityGroupViewModel> Days { get; init; } =
        Array.Empty<TeacherDayAvailabilityGroupViewModel>();

    public IReadOnlyList<TeacherAvailabilityExceptionItemViewModel> Exceptions { get; init; } =
        Array.Empty<TeacherAvailabilityExceptionItemViewModel>();

    public UpdateTeacherSettingsInputViewModel Settings { get; init; } = new();

    public AddTeacherAvailabilitySlotInputViewModel NewSlot { get; init; } = new();

    public AddTeacherAvailabilityExceptionInputViewModel NewException { get; init; } = new();

    public int WorkingDayCount => Days.Count(d => d.IsWorkingDay);

    public int TotalWeeklyMinutes => Days.Sum(d => d.TotalMinutes);
}

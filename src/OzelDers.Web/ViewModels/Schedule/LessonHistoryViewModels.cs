using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.ViewModels.Schedule;

/// <summary>
/// Ders geçmişi ekranında gerçekleşme ve eksik işlem durumu filtresi (FR-110).
/// </summary>
public enum LessonHistoryStatusFilter
{
    All = 0,
    ActionRequired = 1,
    PendingAttendance = 2,
    PendingFeeDecision = 3,
    Attended = 4,
    Absent = 5,
    Cancelled = 6
}

/// <summary>
/// Ders geçmişi ekranında ders türü filtresi seçeneği.
/// </summary>
public class LessonHistorySubjectFilterOptionViewModel
{
    public int SubjectId { get; init; }

    public required string Name { get; init; }

    public bool IsArchived { get; init; }
}

/// <summary>
/// Geçmiş dersler tablosunda tek bir ders oturumunu, yoklama/gerçekleşme durumunu ve
/// ödeme durumunu ayrı ayrı gösteren görünüm satırı (FR-107..FR-113).
/// </summary>
public class LessonHistoryItemViewModel
{
    public int LessonId { get; init; }

    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public int SubjectId { get; init; }

    public required string SubjectName { get; init; }

    public DateOnly LessonDate { get; init; }

    public required string DayNameTr { get; init; }

    public DateTime StartUtc { get; init; }

    public DateTime EndUtc { get; init; }

    public DateTime StartLocal { get; init; }

    public DateTime EndLocal { get; init; }

    public int DurationMinutes { get; init; }

    public decimal SessionFeeSnapshot { get; init; }

    public LessonStatus Status { get; init; }

    public LessonAttendanceStatus AttendanceStatus { get; init; }

    public LessonFeeDecision FeeDecision { get; init; }

    public LessonChargeState? ChargeState { get; init; }

    public decimal AccruedChargeAmount { get; init; }

    public decimal PaidAmount { get; init; }

    public decimal RemainingBalance =>
        HasActiveCharge
            ? Math.Max(0m, decimal.Round(AccruedChargeAmount - PaidAmount, 2))
            : 0m;

    public string? Notes { get; init; }

    public bool IsPendingAttendanceVerification { get; init; }

    public bool IsPendingFeeDecision =>
        AttendanceStatus == LessonAttendanceStatus.Absent &&
        FeeDecision == LessonFeeDecision.Pending;

    public bool HasActiveCharge =>
        ChargeState == LessonChargeState.Active && AccruedChargeAmount > 0m;

    public LessonPaymentStatus PaymentStatus =>
        !HasActiveCharge
            ? LessonPaymentStatus.NotApplicable
            : PaidAmount <= 0m
                ? LessonPaymentStatus.Unpaid
                : PaidAmount >= AccruedChargeAmount
                    ? LessonPaymentStatus.Paid
                    : LessonPaymentStatus.PartiallyPaid;

    public bool HasMissingAction =>
        IsPendingAttendanceVerification ||
        IsPendingFeeDecision ||
        PaymentStatus is LessonPaymentStatus.Unpaid or LessonPaymentStatus.PartiallyPaid;

    public string TimeRangeText => $"{StartLocal:HH:mm} – {EndLocal:HH:mm}";

    public string AttendanceBadgeText =>
        AttendanceStatus switch
        {
            LessonAttendanceStatus.Attended => "Geldi • Tamamlandı",
            LessonAttendanceStatus.Absent when FeeDecision == LessonFeeDecision.Charge => "Gelmedi • Ücret Alınacak",
            LessonAttendanceStatus.Absent when FeeDecision == LessonFeeDecision.Waive => "Gelmedi • Muaf",
            LessonAttendanceStatus.Absent => "Gelmedi • Ücret Kararı Bekliyor",
            _ when Status == LessonStatus.Cancelled => "İptal Edildi",
            _ when IsPendingAttendanceVerification => "Yoklama Bekliyor",
            _ => "Planlandı"
        };

    public string AttendanceBadgeCssClass =>
        AttendanceStatus switch
        {
            LessonAttendanceStatus.Attended => "bg-success-subtle text-success-emphasis",
            LessonAttendanceStatus.Absent when FeeDecision == LessonFeeDecision.Pending => "bg-warning-subtle text-warning-emphasis",
            LessonAttendanceStatus.Absent => "bg-danger-subtle text-danger-emphasis",
            _ when Status == LessonStatus.Cancelled => "bg-secondary-subtle text-secondary-emphasis",
            _ when IsPendingAttendanceVerification => "bg-warning-subtle text-warning-emphasis",
            _ => "bg-primary-subtle text-primary-emphasis"
        };

    public string PaymentBadgeText =>
        PaymentStatus switch
        {
            LessonPaymentStatus.Paid => "Tam Ödendi",
            LessonPaymentStatus.PartiallyPaid => $"Kısmi ({PaidAmount:N0}/{AccruedChargeAmount:N0} ₺)",
            LessonPaymentStatus.Unpaid => $"Ödenmedi ({RemainingBalance:N0} ₺)",
            _ when IsPendingAttendanceVerification => "Yoklama Bekleniyor",
            _ when IsPendingFeeDecision => "Ücret Kararı Bekleniyor",
            _ => "Ödeme Gerekmiyor"
        };

    public string PaymentBadgeCssClass =>
        PaymentStatus switch
        {
            LessonPaymentStatus.Paid => "bg-success-subtle text-success-emphasis",
            LessonPaymentStatus.PartiallyPaid => "bg-info-subtle text-info-emphasis",
            LessonPaymentStatus.Unpaid => "bg-danger-subtle text-danger-emphasis",
            _ when IsPendingAttendanceVerification || IsPendingFeeDecision => "bg-warning-subtle text-warning-emphasis",
            _ => "bg-light text-muted border"
        };
}

/// <summary>
/// Ders geçmişi ve eksik işlemler ekran görünüm modeli (FR-107..FR-113).
/// </summary>
public class LessonHistoryViewModel
{
    public int? StudentId { get; init; }

    public int? SubjectId { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public LessonHistoryStatusFilter StatusFilter { get; init; } = LessonHistoryStatusFilter.All;

    public LessonPaymentStatus? PaymentStatusFilter { get; init; }

    public int TotalFilteredCount => Items.Count;

    public int PendingAttendanceCount { get; init; }

    public int PendingFeeDecisionCount { get; init; }

    public int UnpaidOrPartialCount { get; init; }

    public decimal TotalAccruedAmount { get; init; }

    public decimal TotalRemainingBalance { get; init; }

    public IReadOnlyList<PaymentStudentFilterOptionViewModel> AvailableStudents { get; init; } =
        Array.Empty<PaymentStudentFilterOptionViewModel>();

    public IReadOnlyList<LessonHistorySubjectFilterOptionViewModel> AvailableSubjects { get; init; } =
        Array.Empty<LessonHistorySubjectFilterOptionViewModel>();

    public IReadOnlyList<LessonHistoryItemViewModel> Items { get; init; } =
        Array.Empty<LessonHistoryItemViewModel>();
}

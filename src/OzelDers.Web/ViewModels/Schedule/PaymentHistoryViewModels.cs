using System.ComponentModel.DataAnnotations;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Infrastructure;

namespace OzelDers.Web.ViewModels.Schedule;

/// <summary>
/// Ödeme geçmişi ekranında öğrenci filtresi seçeneği (FR-077).
/// </summary>
public class PaymentStudentFilterOptionViewModel
{
    public int StudentId { get; init; }

    public required string FullName { get; init; }

    public bool IsArchived { get; init; }
}

/// <summary>
/// Bir tahsilatın (Payment) dağıtıldığı tek bir ders oturumu özeti.
/// </summary>
public class PaymentAllocatedLessonItemViewModel
{
    public int AllocationId { get; init; }

    public int LessonChargeId { get; init; }

    public int LessonId { get; init; }

    public required string SubjectName { get; init; }

    public DateOnly LessonDate { get; init; }

    public required string TimeRangeText { get; init; }

    public decimal ChargeAmount { get; init; }

    public decimal AllocatedAmount { get; init; }
}

/// <summary>
/// Ödeme denetim izi (AuditLog) görünüm satırı (FR-081, BR-09).
/// </summary>
public class PaymentAuditLogItemViewModel
{
    public int Id { get; init; }

    public int EntityId { get; init; }

    public required string Action { get; init; }

    public DateTime OccurredAtUtc { get; init; }

    public required string ChangeSummary { get; init; }

    public string ActionBadgeText =>
        Action switch
        {
            "PaymentVoided" => "Tahsilat İptal Edildi",
            "PaymentCorrected" => "Tutar / Dağıtım Düzeltildi",
            "PaymentMetadataUpdated" => "Yöntem / Not Güncellendi",
            _ => Action
        };

    public string ActionBadgeCssClass =>
        Action switch
        {
            "PaymentVoided" => "bg-danger-subtle text-danger-emphasis",
            "PaymentCorrected" => "bg-warning-subtle text-warning-emphasis",
            "PaymentMetadataUpdated" => "bg-info-subtle text-info-emphasis",
            _ => "bg-secondary-subtle text-secondary-emphasis"
        };
}

/// <summary>
/// Filtrelenebilir ödeme geçmişi tablosunda tek bir tahsilat satırı (FR-076, FR-077, FR-080, FR-081).
/// </summary>
public class PaymentHistoryItemViewModel
{
    public int PaymentId { get; init; }

    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public decimal Amount { get; init; }

    /// <summary>
    /// Bu ödeme yapılmadan hemen önce öğrencinin geçerli tahakkuk ve önceki tahsilatlarına göre hesaplanan borcu.
    /// İptal edilmiş (Void) ödemelerde null döner.
    /// </summary>
    public decimal? BalanceBeforePayment { get; init; }

    /// <summary>
    /// Bu ödeme sonrasında öğrencinin kalan borcu (BalanceBeforePayment - Amount).
    /// İptal edilmiş (Void) ödemelerde null döner.
    /// </summary>
    public decimal? BalanceAfterPayment { get; init; }

    public DateTime ReceivedAtUtc { get; init; }

    public DateTime ReceivedAtLocal { get; init; }

    public PaymentMethod Method { get; init; }

    public string? Note { get; init; }

    public bool IsVoided { get; init; }

    public DateTime? VoidedAtUtc { get; init; }

    public string? VoidReason { get; init; }

    public IReadOnlyList<PaymentAllocatedLessonItemViewModel> Allocations { get; init; } =
        Array.Empty<PaymentAllocatedLessonItemViewModel>();

    public string MethodText =>
        Method switch
        {
            PaymentMethod.Cash => "Nakit",
            PaymentMethod.BankTransfer => "Havale / EFT",
            PaymentMethod.Card => "Kart",
            _ => "Diğer"
        };
}

/// <summary>
/// Öğretmenin filtrelenebilir ödeme geçmişi ve denetim izi ekran görünüm modeli (FR-076..FR-081, BR-09).
/// </summary>
public class PaymentHistoryViewModel
{
    public int? StudentId { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public PaymentMethod? Method { get; init; }

    public bool IncludeVoided { get; init; }

    // Üst bölüm 3 genel finansal bilgi kartı (öğretmenin tüm aktif kayıtları üzerinden)
    public decimal TotalAccruedAmount { get; init; }

    public decimal TotalCollectedAmount { get; init; }

    public decimal TotalReceivableAmount => Math.Max(0m, decimal.Round(TotalAccruedAmount - TotalCollectedAmount, 2));

    // Filtrelenen toplamlar
    public decimal FilteredActiveTotalAmount { get; init; }

    public int FilteredActiveCount { get; init; }

    public int FilteredVoidedCount { get; init; }

    // Sayfalama (C1)
    public int CurrentPage { get; init; } = 1;

    public int PageSize { get; init; } = 15;

    public int TotalMatchingCount { get; init; }

    public int TotalPages => TotalMatchingCount == 0 ? 1 : (int)Math.Ceiling(TotalMatchingCount / (double)PageSize);

    public bool HasPreviousPage => CurrentPage > 1;

    public bool HasNextPage => CurrentPage < TotalPages;

    public IReadOnlyList<PaymentStudentFilterOptionViewModel> AvailableStudents { get; init; } =
        Array.Empty<PaymentStudentFilterOptionViewModel>();

    public IReadOnlyList<PaymentHistoryItemViewModel> Payments { get; init; } =
        Array.Empty<PaymentHistoryItemViewModel>();

    public IReadOnlyList<PaymentAuditLogItemViewModel> RecentAuditLogs { get; init; } =
        Array.Empty<PaymentAuditLogItemViewModel>();
}

/// <summary>
/// Tek bir tahsilatın detayını, dağıtım satırlarını, düzeltme/iptal formlarını ve denetim geçmişini taşıyan model (FR-080, FR-081).
/// </summary>
public class PaymentDetailsViewModel
{
    public required PaymentHistoryItemViewModel Payment { get; init; }

    public decimal MaxCorrectableAmount { get; init; }

    public IReadOnlyList<PaymentAuditLogItemViewModel> AuditLogs { get; init; } =
        Array.Empty<PaymentAuditLogItemViewModel>();
}

/// <summary>
/// Hatalı bir ödemeyi silmeden gerekçesiyle iptal (Void) etme girdi modeli (FR-080, FR-081, BR-09).
/// </summary>
public class VoidPaymentInputViewModel
{
    [Required]
    public int PaymentId { get; set; }

    [Required(ErrorMessage = "Ödeme iptal gerekçesini belirtmeniz zorunludur.")]
    [StringLength(500, MinimumLength = 3, ErrorMessage = "İptal gerekçesi en az 3, en fazla 500 karakter olmalıdır.")]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Hatalı bir ödemenin tutarını, yöntemini veya notunu kontrollü şekilde düzeltme girdi modeli (FR-080, FR-081, BR-07, BR-09).
/// </summary>
public class CorrectPaymentInputViewModel
{
    [Required]
    public int PaymentId { get; set; }

    [TurkishCurrency]
    [Required(ErrorMessage = "Lütfen düzeltilmiş tahsilat tutarını giriniz.")]
    [Range(0.01, 1000000, ErrorMessage = "Tahsilat tutarı 0'dan büyük olmalıdır.")]
    public decimal NewAmount { get; set; }

    [Required(ErrorMessage = "Lütfen ödeme yöntemini seçiniz.")]
    public PaymentMethod NewMethod { get; set; }

    [StringLength(500, ErrorMessage = "Tahsilat notu en fazla 500 karakter olabilir.")]
    public string? NewNote { get; set; }

    [Required(ErrorMessage = "Düzeltme gerekçesini belirtmeniz zorunludur.")]
    [StringLength(500, MinimumLength = 3, ErrorMessage = "Düzeltme gerekçesi en az 3, en fazla 500 karakter olmalıdır.")]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Ödeme Düzelt modalı açıldığında gösterilen güncel bakiye, maksimum güvenli düzeltme tutarı ve
/// sonraki geçmiş satırlarına olası etki önizleme modeli (Aşama C3).
/// </summary>
public class PaymentCorrectionPreviewViewModel
{
    public int PaymentId { get; init; }

    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public decimal CurrentAmount { get; init; }

    public PaymentMethod CurrentMethod { get; init; }

    public string? CurrentNote { get; init; }

    public DateTime ReceivedAtLocal { get; init; }

    public decimal StudentTotalAccrued { get; init; }

    public decimal StudentOtherActivePaymentsTotal { get; init; }

    public decimal StudentCurrentRemainingDebt { get; init; }

    public decimal MaxSafeCorrectableAmount { get; init; }

    public int SubsequentActivePaymentsCount { get; init; }

    public bool HasSubsequentPayments => SubsequentActivePaymentsCount > 0;
}

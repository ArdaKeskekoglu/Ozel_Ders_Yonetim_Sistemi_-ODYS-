using System.ComponentModel.DataAnnotations;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Infrastructure;

namespace OzelDers.Web.ViewModels.Schedule;

/// <summary>
/// Tek bir ders oturumunun tahakkuk eden açık borcuna tam veya kısmi ödeme (tahsilat) kaydetmek için kullanılan girdi modeli
/// (FR-071, FR-072, FR-073, FR-082, BR-06, BR-07).
/// </summary>
public class RecordFullLessonPaymentInputViewModel
{
    [Required]
    public int LessonId { get; set; }

    /// <summary>
    /// Alınan ödeme tutarı. Belirtilmezse (null veya 0) kalan açık borcun tamamı tahsil edilir (Tam ödeme);
    /// kalan borçtan küçük pozitif bir değer girilirse kısmi ödeme kaydedilir (FR-073).
    /// </summary>
    [TurkishCurrency]
    public decimal? Amount { get; set; }

    [Required(ErrorMessage = "Lütfen ödeme yöntemini seçiniz.")]
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [StringLength(500, ErrorMessage = "Tahsilat notu en fazla 500 karakter olabilir.")]
    public string? Note { get; set; }

    public DateOnly? ReturnDate { get; set; }

    public bool ReturnToDetails { get; set; } = true;
}

/// <summary>
/// Tek bir ders tahakkuku için kısmi veya tam ödeme kaydetme girdi modeli (FR-071, FR-073, BR-07).
/// </summary>
public class RecordLessonPaymentInputViewModel
{
    [Required]
    public int LessonId { get; set; }

    [TurkishCurrency]
    [Required(ErrorMessage = "Lütfen tahsilat tutarını giriniz.")]
    [Range(0.01, 1000000, ErrorMessage = "Tahsilat tutarı 0'dan büyük olmalıdır.")]
    public decimal Amount { get; set; }

    [Required(ErrorMessage = "Lütfen ödeme yöntemini seçiniz.")]
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [StringLength(500, ErrorMessage = "Tahsilat notu en fazla 500 karakter olabilir.")]
    public string? Note { get; set; }

    public DateOnly? ReturnDate { get; set; }

    public bool ReturnToDetails { get; set; } = true;
}

/// <summary>
/// Toplu tahsilat ekranında öğrencinin açık (ödenmemiş veya kısmen ödenmiş) bir ders tahakkuku satırını temsil eder (FR-073, FR-074, DEC-03).
/// </summary>
public class OpenLessonChargeItemViewModel
{
    public int LessonChargeId { get; init; }

    public int LessonId { get; init; }

    public int StudentSubjectId { get; init; }

    public required string SubjectName { get; init; }

    public DateOnly LessonDate { get; init; }

    public required string DayNameTr { get; init; }

    public DateTime StartUtc { get; init; }

    public DateTime StartLocal { get; init; }

    public DateTime EndLocal { get; init; }

    public int DurationMinutes { get; init; }

    public decimal ChargeAmount { get; init; }

    public decimal PaidAmount { get; init; }

    public decimal RemainingBalance => Math.Max(0m, decimal.Round(ChargeAmount - PaidAmount, 2));

    public LessonPaymentStatus PaymentStatus =>
        PaidAmount <= 0m
            ? LessonPaymentStatus.Unpaid
            : PaidAmount >= ChargeAmount
                ? LessonPaymentStatus.Paid
                : LessonPaymentStatus.PartiallyPaid;

    public string TimeRangeText => $"{StartLocal:HH:mm} – {EndLocal:HH:mm}";
}

/// <summary>
/// Toplu tahsilatta tek bir açık tahakkuka (LessonChargeId) ayrılacak tutar girdisi (BR-06, BR-07).
/// </summary>
public class PaymentAllocationInputItemViewModel
{
    public int LessonChargeId { get; set; }

    public bool IsSelected { get; set; } = true;

    [TurkishCurrency]
    public decimal? AllocatedAmount { get; set; }
}

/// <summary>
/// Bir öğrencinin birden fazla açık ders tahakkuku için kısmi veya toplu ödeme kaydetme ekran ve form modeli
/// (FR-073, FR-074, FR-075, BR-06, BR-07, DEC-03).
/// </summary>
public class StudentBatchPaymentViewModel
{
    public int StudentId { get; set; }

    public string StudentFullName { get; set; } = string.Empty;

    public decimal TotalOpenAccruedAmount => OpenCharges.Sum(c => c.ChargeAmount);

    public decimal TotalAlreadyPaidOnOpenCharges => OpenCharges.Sum(c => c.PaidAmount);

    public decimal TotalRemainingBalance => OpenCharges.Sum(c => c.RemainingBalance);

    /// <summary>
    /// Öğrenciden alınan toplam tahsilat tutarı (decimal(18,2), > 0).
    /// </summary>
    [TurkishCurrency]
    [Required(ErrorMessage = "Lütfen alınan toplam tahsilat tutarını giriniz.")]
    [Range(0.01, 1000000, ErrorMessage = "Tahsilat tutarı 0'dan büyük olmalıdır.")]
    public decimal PaymentAmount { get; set; }

    /// <summary>
    /// true ise PaymentAmount tutarı seçili açık tahakkuklara en eski ders tarihinden başlayarak (FIFO)
    /// otomatik dağıtılır; false ise öğretmenin her ders satırı için girdiği AllocatedAmount değerleri kullanılır (DEC-03).
    /// </summary>
    public bool AutoDistributeOldestFirst { get; set; } = true;

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [StringLength(500, ErrorMessage = "Tahsilat notu en fazla 500 karakter olabilir.")]
    public string? Note { get; set; }

    /// <summary>
    /// Mükerrer POST / çift tıklama koruması için istemci tarafında üretilen benzersiz işlem kimliği (C2).
    /// </summary>
    [StringLength(100)]
    public string? ClientRequestId { get; set; }

    public List<PaymentAllocationInputItemViewModel> Allocations { get; set; } = new();

    public IReadOnlyList<OpenLessonChargeItemViewModel> OpenCharges { get; set; } =
        Array.Empty<OpenLessonChargeItemViewModel>();
}

/// <summary>
/// Öğrenci detay sayfasında veya ödeme özetinde tek bir tahsilat (Payment) hareketini temsil eder (FR-020, FR-076).
/// </summary>
public class StudentPaymentSummaryItemViewModel
{
    public int PaymentId { get; init; }

    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public decimal Amount { get; init; }

    public DateTime ReceivedAtUtc { get; init; }

    public PaymentMethod Method { get; init; }

    public string? Note { get; init; }

    public int AllocatedLessonCount { get; init; }

    public bool IsVoided { get; init; }

    public string? VoidReason { get; init; }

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
/// Öğretmenin alacak ve bakiye ekranında tek bir öğrencinin finansal bakiye satırını temsil eder
/// (FR-020, FR-075, FR-078, FR-079, FR-135).
/// Kesin Kural: RemainingBalance == TotalAccruedAmount - TotalPaidAmount (Tahakkuk - Tahsilat = Kalan Borç).
/// </summary>
public class StudentBalanceSummaryItemViewModel
{
    public int StudentId { get; init; }

    public required string StudentFullName { get; init; }

    public string? PhoneNumber { get; init; }

    public bool IsArchived { get; init; }

    public int AccruedLessonCount { get; init; }

    public int OpenChargeLessonCount { get; init; }

    public decimal TotalAccruedAmount { get; init; }

    public decimal TotalPaidAmount { get; init; }

    public decimal RemainingBalance => Math.Max(0m, decimal.Round(TotalAccruedAmount - TotalPaidAmount, 2));

    public DateTime? LastPaymentAtUtc { get; init; }

    public bool HasOpenBalance => RemainingBalance > 0m;
}

/// <summary>
/// Öğretmenin tüm öğrencilerinden toplam tahakkuk, toplam tahsilat ve toplam kalan alacaklarını
/// ve öğrenci bazında bakiye hesaplarını gösteren görünüm modeli (FR-075, FR-078, FR-079, FR-135).
/// </summary>
public class TeacherReceivablesSummaryViewModel
{
    public string? SearchTerm { get; init; }

    public bool OnlyWithOpenBalance { get; init; }

    public decimal TotalAccruedAmount { get; init; }

    public decimal TotalCollectedAmount { get; init; }

    /// <summary>
    /// Toplam Kalan Alacak = Toplam Aktif Tahakkuk - Toplam Aktif Tahsilat (FR-075, FR-079).
    /// </summary>
    public decimal TotalReceivableAmount => Math.Max(0m, decimal.Round(TotalAccruedAmount - TotalCollectedAmount, 2));

    public int TotalStudentsWithOpenBalanceCount { get; init; }

    public int TotalOpenLessonChargesCount { get; init; }

    public IReadOnlyList<StudentBalanceSummaryItemViewModel> StudentBalances { get; init; } =
        Array.Empty<StudentBalanceSummaryItemViewModel>();
}

/// <summary>
/// Bir ders tahakkukuna (LessonCharge) veya öğrenciye yapılmış tahsilat dağıtımı özet satırı.
/// </summary>
public class LessonPaymentHistoryItemViewModel
{
    public int PaymentId { get; init; }

    public int AllocationId { get; init; }

    public decimal AllocatedAmount { get; init; }

    public decimal TotalPaymentAmount { get; init; }

    public DateTime ReceivedAtUtc { get; init; }

    public PaymentMethod Method { get; init; }

    public string? Note { get; init; }

    public bool IsVoided { get; init; }

    public string MethodText =>
        Method switch
        {
            PaymentMethod.Cash => "Nakit",
            PaymentMethod.BankTransfer => "Havale / EFT",
            PaymentMethod.Card => "Kart",
            _ => "Diğer"
        };
}

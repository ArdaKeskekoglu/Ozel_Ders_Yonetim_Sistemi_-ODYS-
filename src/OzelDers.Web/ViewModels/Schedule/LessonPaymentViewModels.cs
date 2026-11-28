using System.ComponentModel.DataAnnotations;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.ViewModels.Schedule;

/// <summary>
/// Tek bir ders oturumunun tahakkuk eden açık borcunu tamamen tahsil etmek için kullanılan girdi modeli (FR-071, FR-072, FR-082, BR-06, BR-07).
/// </summary>
public class RecordFullLessonPaymentInputViewModel
{
    [Required]
    public int LessonId { get; set; }

    [Required(ErrorMessage = "Lütfen ödeme yöntemini seçiniz.")]
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [StringLength(500, ErrorMessage = "Tahsilat notu en fazla 500 karakter olabilir.")]
    public string? Note { get; set; }

    public DateOnly? ReturnDate { get; set; }

    public bool ReturnToDetails { get; set; } = true;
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

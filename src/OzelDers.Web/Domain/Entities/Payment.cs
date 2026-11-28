using OzelDers.Web.Domain.Common;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Öğretmenin bir öğrenciden aldığı tahsilat (ödeme) kaydı (FR-071..FR-082, BR-06..BR-09).
/// Kesin İş Kuralları:
/// - Tahsilat (Payment), tahakkuktan (LessonCharge) ayrıdır ve PaymentAllocations üzerinden bir veya
///   birden fazla tahakkuka dağıtılır (BR-06).
/// - Toplam dağıtım tutarı ödeme tutarını aşamaz (BR-07).
/// - Hatalı ödemeler fiziksel olarak silinmek yerine VoidedAtUtc ile iptal/geçersiz işaretlenerek denetim izi korunur (BR-09).
/// </summary>
public class Payment : BaseEntity
{
    public required string TeacherId { get; set; }

    public int StudentId { get; set; }

    /// <summary>
    /// Alınan toplam ödeme tutarı (decimal(18,2), > 0) (BR-08).
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// Tahsilatın alındığı tarih ve saat (UTC).
    /// </summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>
    /// Ödeme yöntemi (Nakit, Havale/EFT, Kart, Diğer).
    /// </summary>
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    /// <summary>
    /// Tahsilata ilişkin açıklama veya dekont/makbuz notu.
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// Ödeme kaydı iptal edildiyse / geçersiz kılındıysa iptal zamanı (UTC) (FR-080, FR-081, BR-09).
    /// Null ise ödeme aktiftir.
    /// </summary>
    public DateTime? VoidedAtUtc { get; set; }

    /// <summary>
    /// Ödeme iptal / düzeltme gerekçesi.
    /// </summary>
    public string? VoidReason { get; set; }

    public bool IsVoided => VoidedAtUtc.HasValue;

    public ApplicationUser? Teacher { get; set; }

    public Student? Student { get; set; }

    public ICollection<PaymentAllocation> Allocations { get; set; } = new List<PaymentAllocation>();
}

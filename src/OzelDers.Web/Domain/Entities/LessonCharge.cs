using OzelDers.Web.Domain.Common;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Bir ders oturumu (Lesson) için kesinleşmiş ücret tahakkuku varlığı (FR-069, FR-070, BR-04, BR-08, BR-15).
/// Kesin İş Kuralları:
/// - Tek bir ders oturumu (LessonId) için en fazla BİR tahakkuk kaydı bulunabilir (IX_LessonCharges_LessonId Unique).
///   Aynı ders için çift tahakkuk (duplicate charge) kesinlikle oluşamaz (BR-15).
/// - Öğrenci derse geldiğinde (Attended) veya öğretmen devamsızlıkta ücret alınmasına karar verdiğinde (FeeDecision == Charge),
///   dersin dondurulmuş oturum ücreti (Lesson.SessionFeeSnapshot) üzerinden Active tahakkuk oluşur (BR-04, BR-05).
/// - Sonradan muafiyet (Waive) veya iptal kararı verilirse kayıt silinmez; Amount = 0m ve State = Waived olarak güncellenir.
/// </summary>
public class LessonCharge : BaseEntity
{
    public int LessonId { get; set; }

    /// <summary>
    /// Kesinleşen tahakkuk tutarı (Active durumda Lesson.SessionFeeSnapshot, Waived durumda 0.00 TL) (BR-08).
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// Tahakkukun güncel durumu (Active veya Waived).
    /// </summary>
    public LessonChargeState State { get; set; } = LessonChargeState.Active;

    /// <summary>
    /// Tahakkukun oluşma veya muaf tutulma açıklaması / denetim notu.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Tahakkukun ilk oluşturulduğu zaman (UTC).
    /// </summary>
    public DateTime AccruedAtUtc { get; set; }

    public Lesson? Lesson { get; set; }

    public ICollection<PaymentAllocation> PaymentAllocations { get; set; } = new List<PaymentAllocation>();
}

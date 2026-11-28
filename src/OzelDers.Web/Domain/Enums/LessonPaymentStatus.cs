namespace OzelDers.Web.Domain.Enums;

/// <summary>
/// Bir ders tahakkukunun (LessonCharge) açık tutarı ve aktif ödeme dağıtımlarından (PaymentAllocations)
/// hesaplanan tahsilat durumu (docs/03-is-kurallari.md, FR-071..FR-075, FR-082).
/// Not: Bu durum veritabanında ayrıca sabit sütun olarak tutulmaz; tahakkuk tutarı ve aktif tahsilat
/// dağıtımlarından dinamik ve tutarlı biçimde türetilir.
/// </summary>
public enum LessonPaymentStatus
{
    /// <summary>
    /// Henüz aktif bir ücret tahakkuku oluşmadı veya ders ücretinden muaf tutuldu (Waived).
    /// </summary>
    NotApplicable = 0,

    /// <summary>
    /// Aktif tahakkuk oluştu ancak henüz hiç ödeme alınmadı (PaidAmount == 0).
    /// </summary>
    Unpaid = 1,

    /// <summary>
    /// Kısmi ödeme alındı, kalan açık bakiye var (0 &lt; PaidAmount &lt; ChargeAmount).
    /// </summary>
    PartiallyPaid = 2,

    /// <summary>
    /// Ders ücreti tamamen tahsil edildi, kalan borç 0.00 TL (PaidAmount &gt;= ChargeAmount).
    /// </summary>
    Paid = 3
}

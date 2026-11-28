namespace OzelDers.Web.Domain.Enums;

/// <summary>
/// Tek bir ders oturumuna bağlı ücret tahakkuku (LessonCharge) durumu (FR-069, FR-070, BR-04, BR-15).
/// </summary>
public enum LessonChargeState
{
    /// <summary>
    /// Aktif tahakkuk: Ders gerçekleştiği (Attended) veya öğretmenin devamsızlıkta ücret alınmasına
    /// karar verdiği (FeeDecision == Charge) için dersin SessionFeeSnapshot tutarı öğrenciye borç tahakkuk etmiştir.
    /// </summary>
    Active = 1,

    /// <summary>
    /// Muaf / İptal edildi: Öğretmen sonradan ücret kararını muaf (Waive) olarak değiştirdiğinde veya ders iptal edildiğinde
    /// geçmiş tahakkuk kaydı silinmek yerine tutarı 0.00 TL ve durumu Waived yapılarak denetim izi korunur.
    /// </summary>
    Waived = 2
}

using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// İptal, arşiv, ücret ve ödeme düzeltmeleri gibi kritik işlemler için kalıcı denetim izi kaydı
/// (FR-080, FR-081, BR-09, DEC-12, docs/05-mimari-veri-modeli.md).
/// </summary>
public class AuditLog : BaseEntity
{
    public required string TeacherId { get; set; }

    public required string ActorId { get; set; }

    /// <summary>
    /// Etkilenen varlık türü (örn. "Payment", "LessonCharge", "Lesson").
    /// </summary>
    public required string EntityType { get; set; }

    /// <summary>
    /// Etkilenen varlığın birincil anahtarı (Id).
    /// </summary>
    public int EntityId { get; set; }

    /// <summary>
    /// Gerçekleştirilen işlem türü (örn. "PaymentVoided", "PaymentCorrected", "PaymentMetadataUpdated").
    /// </summary>
    public required string Action { get; set; }

    /// <summary>
    /// İşlemin gerçekleştiği zaman (UTC).
    /// </summary>
    public DateTime OccurredAtUtc { get; set; }

    /// <summary>
    /// Eski/yeni değer farkı ve gerekçeyi içeren okunabilir denetim özeti (gereksiz kişisel veri barındırmaz).
    /// </summary>
    public required string ChangeSummary { get; set; }
}

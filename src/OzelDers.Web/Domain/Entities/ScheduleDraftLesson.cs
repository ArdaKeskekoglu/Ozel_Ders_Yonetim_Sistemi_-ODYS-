using OzelDers.Web.Domain.Common;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Bir program taslağındaki (ScheduleDraft) tek bir ders oturumu satırı (sabit, taşınan veya yeni).
/// Her satır yalnızca tek bir StudentSubjectId'ye bağlıdır (FR-087, Faz 37–39).
/// </summary>
public class ScheduleDraftLesson : BaseEntity
{
    public int DraftId { get; set; }

    /// <summary>
    /// Yeni ders için null; sabit korunan veya taşınan mevcut ders için canlı Lessons.Id değeri.
    /// </summary>
    public int? ExistingLessonId { get; set; }

    public int StudentSubjectId { get; set; }

    public DateTime StartUtc { get; set; }

    public DateTime EndUtc { get; set; }

    /// <summary>
    /// Taşınan mevcut dersin orijinal başlangıç zamanı (önceki → yeni zaman gösterimi için).
    /// </summary>
    public DateTime? OriginalStartUtc { get; set; }

    /// <summary>
    /// Taşınan mevcut dersin orijinal bitiş zamanı.
    /// </summary>
    public DateTime? OriginalEndUtc { get; set; }

    public ScheduleDraftLessonAction Action { get; set; } = ScheduleDraftLessonAction.New;

    public string ValidationStatus { get; set; } = "Valid";

    public ScheduleDraft? Draft { get; set; }

    public Lesson? ExistingLesson { get; set; }

    public StudentSubject? StudentSubject { get; set; }
}

using OzelDers.Web.Domain.Common;
using OzelDers.Web.Domain.Enums;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Otomatik programlama tarafından üretilen, canlı ders programını etkilemeden önizlenip düzenlenebilen
/// tek haftalık program taslağı (FR-096..FR-101, docs/05-mimari-veri-modeli.md, Faz 37–39).
/// </summary>
public class ScheduleDraft : BaseEntity
{
    public required string TeacherId { get; set; }

    /// <summary>
    /// Taslağın kapsadığı haftanın pazartesi günü.
    /// </summary>
    public DateOnly WeekStartDate { get; set; }

    public ScheduleDraftStatus Status { get; set; } = ScheduleDraftStatus.Draft;

    public int Version { get; set; } = 1;

    public int VariantIndex { get; set; }

    public int SlotStepMinutes { get; set; } = 30;

    /// <summary>
    /// Taslak üretildiği andaki müsaitlik, hedef ve mevcut ders durumunun SHA-256 parmak izi.
    /// </summary>
    public required string InputFingerprint { get; set; }

    public int SoftScore { get; set; }

    public int TotalIdleGapMinutes { get; set; }

    /// <summary>
    /// Taslağı yeniden üretme (alternatif isteme) için seçilmiş StudentSubjectId listesi (virgülle ayrılmış).
    /// </summary>
    public string? SelectedStudentSubjectIdsCsv { get; set; }

    /// <summary>
    /// Taslak oluşturulurken taşınabilir seçilmiş mevcut LessonId listesi (virgülle ayrılmış).
    /// </summary>
    public string? MovableLessonIdsCsv { get; set; }

    /// <summary>
    /// Yerleştirilemeyen görevlerin ve gerekçelerinin JSON özeti (FR-100).
    /// </summary>
    public string? UnscheduledSummaryJson { get; set; }

    public DateTime? ApprovedAtUtc { get; set; }

    public ApplicationUser? Teacher { get; set; }

    public ICollection<ScheduleDraftLesson> Lessons { get; set; } = new List<ScheduleDraftLesson>();
}

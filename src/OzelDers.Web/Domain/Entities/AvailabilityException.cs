using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Belirli bir tarih için öğretmen (StudentId = null) veya öğrenciye (Faz 33) ait geçici müsaitlik istisnası
/// (FR-050, FR-056, Faz 32–33).
/// </summary>
public class AvailabilityException : BaseEntity
{
    public required string TeacherId { get; set; }

    public int? StudentId { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>
    /// False: belirtilen gün (veya saat aralığı) kapalı/izinli.
    /// True: belirtilen gün için ek/özel çalışma saat aralığı tanımlı.
    /// </summary>
    public bool IsAvailable { get; set; }

    public TimeOnly? StartLocalTime { get; set; }

    public TimeOnly? EndLocalTime { get; set; }

    public string? Reason { get; set; }

    public ApplicationUser? Teacher { get; set; }

    public Student? Student { get; set; }
}

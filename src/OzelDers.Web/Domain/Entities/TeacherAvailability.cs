using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Öğretmenin haftanın belirli bir günündeki düzenli çalışma saat aralığı (FR-048, FR-049, Faz 32).
/// </summary>
public class TeacherAvailability : BaseEntity
{
    public required string TeacherId { get; set; }

    public DayOfWeek DayOfWeek { get; set; }

    public TimeOnly StartLocalTime { get; set; }

    public TimeOnly EndLocalTime { get; set; }

    public ApplicationUser? Teacher { get; set; }
}

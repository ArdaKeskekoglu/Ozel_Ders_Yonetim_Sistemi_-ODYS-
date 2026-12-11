using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Öğretmenin ders planlama, minimum mola ve günlük maksimum ders yükü ayarları (FR-051, FR-052, Faz 32).
/// </summary>
public class TeacherSetting : BaseEntity
{
    public required string TeacherId { get; set; }

    public int DefaultDurationMinutes { get; set; } = 60;

    public int MinimumBreakMinutes { get; set; } = 15;

    public int MaxDailyTeachingMinutes { get; set; } = 360;

    public bool NotificationsEnabled { get; set; } = true;

    public ApplicationUser? Teacher { get; set; }
}

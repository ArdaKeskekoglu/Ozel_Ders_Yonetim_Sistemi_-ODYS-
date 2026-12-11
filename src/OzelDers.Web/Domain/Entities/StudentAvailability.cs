using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Öğrencinin haftanın belirli bir günündeki düzenli müsait saat aralığı (FR-053..FR-055, Faz 33).
/// </summary>
public class StudentAvailability : BaseEntity
{
    public int StudentId { get; set; }

    public DayOfWeek DayOfWeek { get; set; }

    public TimeOnly StartLocalTime { get; set; }

    public TimeOnly EndLocalTime { get; set; }

    public Student? Student { get; set; }
}

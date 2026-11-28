using OzelDers.Web.Domain.Common;

namespace OzelDers.Web.Domain.Entities;

/// <summary>
/// Bir tahsilatın (Payment) belirli bir ders ücret tahakkukuna (LessonCharge) dağıtılan tutarını temsil eder (FR-071..FR-075, BR-06, BR-07).
/// </summary>
public class PaymentAllocation : BaseEntity
{
    public int PaymentId { get; set; }

    public int LessonChargeId { get; set; }

    /// <summary>
    /// Bu tahakkuka ayrılan / dağıtılan ödeme tutarı (decimal(18,2), > 0).
    /// </summary>
    public decimal Amount { get; set; }

    public Payment? Payment { get; set; }

    public LessonCharge? LessonCharge { get; set; }
}

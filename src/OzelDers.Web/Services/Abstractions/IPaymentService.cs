using OzelDers.Web.Domain.Entities;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.Web.Services.Abstractions;

public sealed record PaymentOperationResult(
    bool Succeeded,
    Payment? Payment,
    string? InfoMessage,
    IReadOnlyList<string> Errors);

/// <summary>
/// Öğretmenin ders ücret tahakkuklarına (LessonCharges) karşı tam ödeme (tahsilat) kaydetmesini,
/// ödeme doğrulamasını ve tahakkuk-tahsilat dağılım bütünlüğünü yürüten servis sözleşmesi
/// (FR-008, FR-071, FR-072, FR-075, FR-082, BR-06..BR-08).
/// </summary>
public interface IPaymentService
{
    /// <summary>
    /// Belirtilen ders oturumunun aktif tahakkuku (LessonCharge) için kalan açık borcun tamamını
    /// tahsil ederek Payment ve PaymentAllocation kaydı oluşturur (FR-071, BR-06, BR-07).
    /// </summary>
    Task<PaymentOperationResult> RecordFullLessonPaymentAsync(
        string teacherId,
        RecordFullLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default);
}

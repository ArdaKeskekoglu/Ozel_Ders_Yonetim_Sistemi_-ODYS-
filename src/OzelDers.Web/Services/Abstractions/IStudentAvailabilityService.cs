using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Abstractions;

/// <summary>
/// Öğrencilerin düzenli haftalık müsaitlik aralıklarını, güncelleme/silme işlemlerini, haftaya/tarihe özel
/// geçici müsaitlik değişikliklerini ve algoritma için efektif haftalık uygunluk pencerelerini yöneten servis
/// (FR-008, FR-053..FR-056, Faz 33).
/// </summary>
public interface IStudentAvailabilityService
{
    Task<StudentAvailabilityPageViewModel?> GetStudentAvailabilityPageAsync(
        string teacherId,
        int studentId,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> AddWeeklySlotAsync(
        string teacherId,
        AddStudentAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> UpdateWeeklySlotAsync(
        string teacherId,
        UpdateStudentAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> DeleteWeeklySlotAsync(
        string teacherId,
        int studentId,
        int slotId,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> ClearDaySlotsAsync(
        string teacherId,
        int studentId,
        DayOfWeek dayOfWeek,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> AddExceptionAsync(
        string teacherId,
        AddStudentAvailabilityExceptionInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> DeleteExceptionAsync(
        string teacherId,
        int studentId,
        int exceptionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Belirtilen hafta (weekStartDate..+6 gün) için öğrencinin düzenli müsaitliklerini ve o haftaya özel
    /// geçici istisnalarını birleştirerek otomatik programlama algoritmasına hazır efektif uygunluk pencerelerini döner.
    /// </summary>
    Task<IReadOnlyList<EffectiveTimeWindow>> GetEffectiveWeeklyWindowsAsync(
        string teacherId,
        int studentId,
        DateOnly weekStartDate,
        CancellationToken cancellationToken = default);
}

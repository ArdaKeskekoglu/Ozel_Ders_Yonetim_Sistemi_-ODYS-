using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Abstractions;

public sealed record AvailabilityOperationResult(
    bool Succeeded,
    string? InfoMessage,
    IReadOnlyList<string> Errors);

/// <summary>
/// Öğretmenin haftalık çalışma gün ve saatlerini, dersler arası minimum mola ile günlük maksimum ders yükü
/// ayarlarını ve tarihe özel çalışma/izin istisnalarını yöneten servis sözleşmesi (FR-048..FR-052, Faz 32).
/// </summary>
public interface ITeacherAvailabilityService
{
    Task<TeacherAvailabilityPageViewModel> GetAvailabilityPageAsync(
        string teacherId,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> AddWeeklySlotAsync(
        string teacherId,
        AddTeacherAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> DeleteWeeklySlotAsync(
        string teacherId,
        int slotId,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> ClearDaySlotsAsync(
        string teacherId,
        DayOfWeek dayOfWeek,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> UpdateSettingsAsync(
        string teacherId,
        UpdateTeacherSettingsInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> AddExceptionAsync(
        string teacherId,
        AddTeacherAvailabilityExceptionInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<AvailabilityOperationResult> DeleteExceptionAsync(
        string teacherId,
        int exceptionId,
        CancellationToken cancellationToken = default);
}

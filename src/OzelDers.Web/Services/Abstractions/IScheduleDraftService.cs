using OzelDers.Web.ViewModels.AutoSchedule;

namespace OzelDers.Web.Services.Abstractions;

public sealed record ScheduleDraftOperationResult(
    bool Succeeded,
    int? DraftId,
    string? InfoMessage,
    IReadOnlyList<string> Errors);

/// <summary>
/// Tek haftalık program taslaklarının (ScheduleDrafts / ScheduleDraftLessons) veritabanına kaydedilmesini,
/// haftalık çizelgede önizlenmesini ve reddedilmesini yöneten servis (FR-096..FR-101, Faz 37).
/// </summary>
public interface IScheduleDraftService
{
    Task<ScheduleDraftOperationResult> GenerateAndSaveDraftAsync(
        string teacherId,
        GenerateScheduleDraftInputViewModel input,
        CancellationToken cancellationToken = default);

    Task<ScheduleDraftPreviewViewModel?> GetDraftPreviewAsync(
        string teacherId,
        int draftId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScheduleDraftSummaryItemViewModel>> GetRecentDraftsAsync(
        string teacherId,
        DateOnly? weekStartDate = null,
        CancellationToken cancellationToken = default);

    Task<ScheduleDraftOperationResult> DiscardDraftAsync(
        string teacherId,
        int draftId,
        CancellationToken cancellationToken = default);
}

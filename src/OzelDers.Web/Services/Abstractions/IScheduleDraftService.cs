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

    /// <summary>
    /// Taslaktaki sabit olmayan (New veya Move) bir dersin tarih/saatini sunucu tarafında tüm zorunlu
    /// kısıtlara (hafta sınırı, müsaitlik, çakışma, minimum mola, günlük maks süre) göre doğrulayarak günceller (FR-098, Faz 38).
    /// </summary>
    Task<ScheduleDraftOperationResult> UpdateDraftLessonTimeAsync(
        string teacherId,
        UpdateDraftLessonTimeInputViewModel input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Taslaktaki yeni önerilen (Action = New) bir dersi taslaktan çıkarır; sabit veya mevcut derslere dokunmaz (FR-098, Faz 38).
    /// </summary>
    Task<ScheduleDraftOperationResult> RemoveDraftLessonAsync(
        string teacherId,
        int draftId,
        int draftLessonId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Mevcut taslağı silmeden aynı hafta, hedef ve sabit/taşınabilir tercihleriyle bir sonraki VariantIndex
    /// üzerinden yeni bir alternatif program taslağı üretir (FR-099, Faz 38).
    /// </summary>
    Task<ScheduleDraftOperationResult> GenerateAlternativeDraftAsync(
        string teacherId,
        int sourceDraftId,
        CancellationToken cancellationToken = default);
}

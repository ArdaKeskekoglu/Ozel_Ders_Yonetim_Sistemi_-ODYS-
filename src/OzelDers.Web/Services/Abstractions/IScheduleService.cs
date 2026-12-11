using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.Web.Services.Abstractions;

public sealed record ScheduleLessonOperationResult(
    bool Succeeded,
    Lesson? Lesson,
    string? InfoMessage,
    IReadOnlyList<string> Errors,
    int CreatedCount = 0);

/// <summary>
/// Öğretmenin haftalık ders çizelgesini, hafta başlangıç/bitiş sınırlarını (Pazartesi–Pazar),
/// önceki/sonraki hafta navigasyon verilerini, manuel ve haftalık tekrarlayan ders ekleme,
/// ders detayı, tek hafta istisnası düzenleme/taşıma, iptal, erteleme, çakışma/eşzamanlılık kontrolü
/// ve uygun koşullarda ders kaldırma işlemlerini yürüten servis sözleşmesi
/// (FR-008, FR-031..FR-047, FR-059).
/// </summary>
public interface IScheduleService
{
    DateOnly GetMondayOfWeek(DateOnly referenceDate);

    Task<WeeklyScheduleViewModel> GetWeeklyScheduleAsync(
        string teacherId,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);

    Task<LessonDetailsViewModel?> GetLessonDetailsAsync(
        string teacherId,
        int lessonId,
        CancellationToken cancellationToken = default);

    Task<CreateLessonViewModel> PrepareCreateLessonViewModelAsync(
        string teacherId,
        DateOnly? date = null,
        int? studentId = null,
        CreateLessonViewModel? existingModel = null,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> CreateLessonAsync(
        string teacherId,
        CreateLessonViewModel model,
        CancellationToken cancellationToken = default);

    Task<EditLessonViewModel?> GetLessonForEditAsync(
        string teacherId,
        int lessonId,
        EditLessonViewModel? existingModel = null,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> UpdateLessonAsync(
        string teacherId,
        EditLessonViewModel model,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> CancelLessonAsync(
        string teacherId,
        int lessonId,
        string? cancelReason = null,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> RestoreCancelledLessonAsync(
        string teacherId,
        int lessonId,
        CancellationToken cancellationToken = default);

    Task<RescheduleLessonViewModel?> GetLessonForRescheduleAsync(
        string teacherId,
        int lessonId,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> RescheduleLessonAsync(
        string teacherId,
        RescheduleLessonViewModel model,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> DeleteLessonAsync(
        string teacherId,
        int lessonId,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> RecordAttendanceAsync(
        string teacherId,
        RecordLessonAttendanceInputViewModel model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// "Öğrenci Geldi" yoklamasını, ders ücret tahakkukunu ve isteğe bağlı tahsilatı (Para getirdi / Para getirmedi)
    /// tek atomik veritabanı transaction'ı içinde kaydeder. Zaten 'Geldi' işaretlenmiş bir dersin mükerrer gönderimini
    /// engelleyerek çift tahakkuk/tahsilatı önler; yetkili sonradan düzeltme işlemi RecordAttendanceAsync üzerinden ayrı korunur.
    /// </summary>
    Task<ScheduleLessonOperationResult> RecordAttendanceWithOptionalPaymentAsync(
        string teacherId,
        RecordAttendanceWithPaymentInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<PendingAttendanceListViewModel> GetPendingAttendanceLessonsAsync(
        string teacherId,
        DateOnly? weekReferenceDate = null,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> BatchRecordAttendanceAsync(
        string teacherId,
        BatchRecordAttendanceInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<ScheduleLessonOperationResult> SetLessonFeeDecisionAsync(
        string teacherId,
        SetLessonFeeDecisionInputViewModel model,
        CancellationToken cancellationToken = default);

    Task<LessonHistoryViewModel> GetLessonHistoryAsync(
        string teacherId,
        int? studentId = null,
        int? subjectId = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        LessonHistoryStatusFilter statusFilter = LessonHistoryStatusFilter.All,
        LessonPaymentStatus? paymentStatusFilter = null,
        CancellationToken cancellationToken = default);

    Task<bool> HasTimeConflictAsync(
        string teacherId,
        DateTime startUtc,
        DateTime endUtc,
        int? excludeLessonId = null,
        CancellationToken cancellationToken = default);
}

using OzelDers.Web.Services.Scheduling;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Abstractions;

/// <summary>
/// Seçilen hafta için öğretmenin çalışma saatlerini, mola/günlük sınır ayarlarını, öğrenci müsaitliklerini,
/// aktif öğrenci–ders türü hedeflerini ve sabit/değiştirilebilir (veya finans/yoklama kilitli) mevcut dersleri
/// bir araya getirerek tek haftalık program önerisi üreten orkestratör servis (FR-084..FR-095, Faz 36).
/// </summary>
public interface IAutoScheduleOrchestrator
{
    /// <summary>
    /// Belirtilen hafta (veya içindeki herhangi bir tarih; pazartesiye hizalanır) için öğretmenin
    /// dahil edebileceği öğrenci–ders türü hedeflerini ve mevcut sabit/değiştirilebilir derslerini hazırlar.
    /// </summary>
    Task<AutoScheduleWeekSetupViewModel> PrepareWeekSetupAsync(
        string teacherId,
        DateOnly referenceDate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğretmenin seçtiği hedefler ve sabit/değiştirilebilir ders tercihleriyle canlı takvimi değiştirmeden
    /// tek haftalık program önerisi üretir.
    /// </summary>
    Task<AutoScheduleProposalResult> GenerateProposalAsync(
        string teacherId,
        AutoScheduleGenerateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğretmenin düzenli çalışma saatleri ile seçilen haftadaki istisnalarını birleştirerek
    /// efektif haftalık çalışma pencerelerini döner.
    /// </summary>
    Task<IReadOnlyList<EffectiveTimeWindow>> GetTeacherEffectiveWeeklyWindowsAsync(
        string teacherId,
        DateOnly weekStartDate,
        CancellationToken cancellationToken = default);
}

using OzelDers.Web.Services.Scheduling;

namespace OzelDers.Web.Services.Abstractions;

/// <summary>
/// Seçilen tek hafta için öğretmen/öğrenci müsaitliklerini, mola ve günlük maksimum süre kurallarını,
/// sabit ve taşınabilir mevcut dersleri gözeterek çakışmasız haftalık program önerisi üreten çekirdek çözücü
/// (FR-085..FR-095, FR-099, FR-100, Faz 35).
/// </summary>
public interface IWeeklyScheduleSolver
{
    WeeklyScheduleSolveResult Solve(
        AutoScheduleContextInput context,
        WeeklyScheduleSolveOptions? options = null);
}

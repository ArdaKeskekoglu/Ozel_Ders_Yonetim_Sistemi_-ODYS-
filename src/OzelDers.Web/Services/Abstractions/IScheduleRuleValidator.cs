using OzelDers.Web.Services.Scheduling;

namespace OzelDers.Web.Services.Abstractions;

/// <summary>
/// Tek haftalık otomatik programlama algoritmasının zorunlu kısıt (hard-constraint) doğrulamasını,
/// görev listesi üretimini ve yumuşak kısıt (soft-score) puanlamasını yürüten saf kural motoru (FR-085..FR-095, Faz 34).
/// </summary>
public interface IScheduleRuleValidator
{
    /// <summary>
    /// Aktif öğrenci–ders türü hedefleri (WeeklyTargetCount) ile mevcut sabit/taşınabilir derslerden
    /// algoritmanın yerleştireceği tekil ders oturumu görevlerini üretir (2×60 dk != 1×120 dk korunur).
    /// </summary>
    IReadOnlyList<LessonDemandTask> BuildSchedulingTasks(AutoScheduleContextInput context);

    /// <summary>
    /// Verilen önerilen haftalık planı 8 zorunlu kısıta karşı doğrular; geçersizse tüm ihlalleri döner.
    /// </summary>
    ScheduleValidationResult ValidatePlan(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> proposedSlots);

    /// <summary>
    /// Backtracking / aday slot filtresi sırasında tek bir yeni adayın mevcut yerleşimlere eklenip eklenemeyeceğini
    /// tüm zorunlu kısıtlar açısından hızlıca doğrular.
    /// </summary>
    ScheduleValidationResult ValidateCandidatePlacement(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> alreadyPlacedSlots,
        ProposedLessonSlot candidate);

    /// <summary>
    /// Geçerli bir haftalık planın gün içi boşluk ve günlük yük dengesine göre yumuşak kısıt puanını hesaplar (FR-095).
    /// </summary>
    ScheduleSoftScore ComputeSoftScore(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> proposedSlots);
}

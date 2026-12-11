using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Scheduling;

/// <summary>
/// Tek haftalık otomatik programlama için 8 zorunlu kısıtı (hard constraints), görev üretimini ve
/// gün içi boşluk azaltma puanlamasını (soft score) uygulayan deterministik kural motoru (FR-085..FR-095, Faz 34).
/// </summary>
public class ScheduleRuleValidator : IScheduleRuleValidator
{
    private const int MinLessonDurationMinutes = 15;

    public IReadOnlyList<LessonDemandTask> BuildSchedulingTasks(AutoScheduleContextInput context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var tasks = new List<LessonDemandTask>();

        // 1) Mevcut taşınabilir (Movable ve kilitli olmayan) dersler ayrı görev olarak eklenir (çoğaltılmaz, tek yeni konum alır)
        var movableLessons = context.ExistingLessons
            .Where(l => !l.IsEffectivelyFixed)
            .OrderBy(l => l.Date)
            .ThenBy(l => l.StartLocalTime)
            .ThenBy(l => l.LessonId)
            .ToList();

        foreach (var movable in movableLessons)
        {
            if (movable.DurationMinutes < MinLessonDurationMinutes)
            {
                continue;
            }

            tasks.Add(new LessonDemandTask(
                TaskKey: $"move-{movable.LessonId}",
                StudentSubjectId: movable.StudentSubjectId,
                StudentId: movable.StudentId,
                SubjectId: movable.SubjectId,
                StudentFullName: movable.StudentFullName,
                SubjectName: movable.SubjectName,
                DurationMinutes: movable.DurationMinutes,
                ExistingLessonId: movable.LessonId,
                OriginalDate: movable.Date,
                OriginalStartLocalTime: movable.StartLocalTime,
                OriginalEndLocalTime: movable.EndLocalTime));
        }

        // 2) Her StudentSubject için haftada halihazırda bulunan (sabit + taşınabilir) oturum sayısı düşülerek eksik oturumlar üretilir
        var existingCountByStudentSubject = context.ExistingLessons
            .GroupBy(l => l.StudentSubjectId)
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var demand in context.Demands
                     .OrderBy(d => d.StudentId)
                     .ThenBy(d => d.StudentSubjectId))
        {
            if (demand.WeeklyTargetCount <= 0 || demand.DefaultDurationMinutes < MinLessonDurationMinutes)
            {
                continue;
            }

            var alreadyInWeek = existingCountByStudentSubject.TryGetValue(demand.StudentSubjectId, out var count)
                ? count
                : 0;
            var remainingNeeded = Math.Max(0, demand.WeeklyTargetCount - alreadyInWeek);

            for (var idx = 1; idx <= remainingNeeded; idx++)
            {
                tasks.Add(new LessonDemandTask(
                    TaskKey: $"new-{demand.StudentSubjectId}-{idx}",
                    StudentSubjectId: demand.StudentSubjectId,
                    StudentId: demand.StudentId,
                    SubjectId: demand.SubjectId,
                    StudentFullName: demand.StudentFullName,
                    SubjectName: demand.SubjectName,
                    DurationMinutes: demand.DefaultDurationMinutes));
            }
        }

        return tasks;
    }

    public ScheduleValidationResult ValidatePlan(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> proposedSlots)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(proposedSlots);

        var violations = new List<ScheduleConstraintViolation>();
        var validStudentSubjectMap = BuildValidStudentSubjectMap(context);
        var existingById = context.ExistingLessons.ToDictionary(l => l.LessonId);

        // Kural 4 & 8: Sabit veya finans/yoklama nedeniyle kilitli dersler plan içinde birebir aynı saatte korunmalıdır
        var fixedExistingLessons = context.ExistingLessons.Where(l => l.IsEffectivelyFixed).ToList();
        foreach (var fixedLesson in fixedExistingLessons)
        {
            var matching = proposedSlots.Where(s => s.ExistingLessonId == fixedLesson.LessonId).ToList();
            if (matching.Count == 0)
            {
                violations.Add(new ScheduleConstraintViolation(
                    ScheduleViolationCode.FixedOrLockedLessonMissing,
                    $"Sabit veya kilitli ders (#{fixedLesson.LessonId} — {fixedLesson.StudentFullName}) plandan çıkarılamaz.",
                    fixedLesson.StudentId,
                    fixedLesson.StudentSubjectId,
                    fixedLesson.LessonId,
                    fixedLesson.Date));
            }
            else if (matching.Count > 1)
            {
                violations.Add(new ScheduleConstraintViolation(
                    ScheduleViolationCode.MovableLessonDuplicated,
                    $"Mevcut ders (#{fixedLesson.LessonId}) planda birden fazla kez yer alamaz.",
                    fixedLesson.StudentId,
                    fixedLesson.StudentSubjectId,
                    fixedLesson.LessonId,
                    fixedLesson.Date));
            }
            else
            {
                var placed = matching[0];
                if (placed.Date != fixedLesson.Date ||
                    placed.StartLocalTime != fixedLesson.StartLocalTime ||
                    placed.EndLocalTime != fixedLesson.EndLocalTime ||
                    placed.StudentSubjectId != fixedLesson.StudentSubjectId)
                {
                    violations.Add(new ScheduleConstraintViolation(
                        ScheduleViolationCode.FixedOrLockedLessonModified,
                        $"Sabit veya kilitli ders (#{fixedLesson.LessonId} — {fixedLesson.StudentFullName}) başka bir tarih/saate taşınamaz.",
                        fixedLesson.StudentId,
                        fixedLesson.StudentSubjectId,
                        fixedLesson.LessonId,
                        placed.Date));
                }
            }
        }

        // Kural 5: Değişebilir mevcut dersler planda çoğaltılamaz (en fazla 1 kez yer alabilir)
        var duplicatedExistingIds = proposedSlots
            .Where(s => s.ExistingLessonId.HasValue)
            .GroupBy(s => s.ExistingLessonId!.Value)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        foreach (var dupId in duplicatedExistingIds)
        {
            if (fixedExistingLessons.Any(f => f.LessonId == dupId))
            {
                continue; // Yukarıda zaten raporlandı
            }

            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.MovableLessonDuplicated,
                $"Taşınabilir mevcut ders (#{dupId}) planda çoğaltılamaz; yalnızca tek bir konuma yerleşebilir.",
                ExistingLessonId: dupId));
        }

        // Tekil slot kuralları (Kural 1, 2, 6)
        foreach (var slot in proposedSlots)
        {
            var isUnchangedFixed = slot.ExistingLessonId.HasValue &&
                existingById.TryGetValue(slot.ExistingLessonId.Value, out var existing) &&
                existing.IsEffectivelyFixed &&
                slot.Date == existing.Date &&
                slot.StartLocalTime == existing.StartLocalTime &&
                slot.EndLocalTime == existing.EndLocalTime;

            ValidateSingleSlotBasics(context, validStudentSubjectMap, slot, isUnchangedFixed, violations);
        }

        // Kural 3 & 7: Günlük bazda öğretmen çakışma, minimum mola, öğrenci çakışma ve günlük maksimum ders süresi
        foreach (var dayGroup in proposedSlots.GroupBy(s => s.Date))
        {
            var orderedDaySlots = dayGroup
                .OrderBy(s => s.StartLocalTime)
                .ThenBy(s => s.EndLocalTime)
                .ToList();

            // Öğretmen günlük maksimum ders süresi (Kural 7)
            var totalDayMinutes = orderedDaySlots.Sum(s => Math.Max(0, s.DurationMinutes));
            if (context.MaxDailyTeachingMinutes > 0 && totalDayMinutes > context.MaxDailyTeachingMinutes)
            {
                violations.Add(new ScheduleConstraintViolation(
                    ScheduleViolationCode.MaxDailyTeachingMinutesExceeded,
                    $"{dayGroup.Key:dd.MM.yyyy} tarihinde toplam ders süresi ({totalDayMinutes} dk), öğretmenin günlük maksimum sınırını ({context.MaxDailyTeachingMinutes} dk) aşıyor.",
                    Date: dayGroup.Key));
            }

            // Öğretmen çakışma ve minimum mola kontrolü (Kural 3)
            for (var i = 0; i < orderedDaySlots.Count - 1; i++)
            {
                var current = orderedDaySlots[i];
                var next = orderedDaySlots[i + 1];

                if (next.StartLocalTime < current.EndLocalTime)
                {
                    violations.Add(new ScheduleConstraintViolation(
                        ScheduleViolationCode.TeacherTimeOverlap,
                        $"{dayGroup.Key:dd.MM.yyyy} tarihinde {current.StartLocalTime:HH\\:mm}–{current.EndLocalTime:HH\\:mm} ile {next.StartLocalTime:HH\\:mm}–{next.EndLocalTime:HH\\:mm} dersleri çakışıyor.",
                        Date: dayGroup.Key));
                }
                else
                {
                    var gapMinutes = (int)(next.StartLocalTime.ToTimeSpan() - current.EndLocalTime.ToTimeSpan()).TotalMinutes;
                    if (gapMinutes < context.MinimumBreakMinutes)
                    {
                        // Her ikisi de mevcut sabit/kilitli ders ise dokunulmadığı için tolere edilir; aksi halde ihlaldir
                        var bothFixed = current.IsFixed && next.IsFixed;
                        if (!bothFixed)
                        {
                            violations.Add(new ScheduleConstraintViolation(
                                ScheduleViolationCode.MinimumBreakViolated,
                                $"{dayGroup.Key:dd.MM.yyyy} tarihinde {current.EndLocalTime:HH\\:mm} ve {next.StartLocalTime:HH\\:mm} arasındaki {gapMinutes} dk ara, minimum mola süresinden ({context.MinimumBreakMinutes} dk) kısa.",
                                Date: dayGroup.Key));
                        }
                    }
                }
            }

            // Öğrenci bazlı çakışma kontrolü (Kural 3)
            foreach (var studentGroup in orderedDaySlots.GroupBy(s => s.StudentId))
            {
                var studentSlots = studentGroup.OrderBy(s => s.StartLocalTime).ToList();
                for (var i = 0; i < studentSlots.Count - 1; i++)
                {
                    if (studentSlots[i + 1].StartLocalTime < studentSlots[i].EndLocalTime)
                    {
                        violations.Add(new ScheduleConstraintViolation(
                            ScheduleViolationCode.StudentTimeOverlap,
                            $"{dayGroup.Key:dd.MM.yyyy} tarihinde aynı öğrenci için çakışan dersler bulunuyor.",
                            StudentId: studentGroup.Key,
                            Date: dayGroup.Key));
                    }
                }
            }
        }

        return new ScheduleValidationResult(violations.Count == 0, violations);
    }

    public ScheduleValidationResult ValidateCandidatePlacement(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> alreadyPlacedSlots,
        ProposedLessonSlot candidate)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(alreadyPlacedSlots);
        ArgumentNullException.ThrowIfNull(candidate);

        var violations = new List<ScheduleConstraintViolation>();
        var validStudentSubjectMap = BuildValidStudentSubjectMap(context);

        ValidateSingleSlotBasics(context, validStudentSubjectMap, candidate, isUnchangedFixed: false, violations);

        if (candidate.ExistingLessonId.HasValue &&
            alreadyPlacedSlots.Any(s => s.ExistingLessonId == candidate.ExistingLessonId))
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.MovableLessonDuplicated,
                $"Mevcut ders (#{candidate.ExistingLessonId.Value}) zaten yerleştirilmiş.",
                candidate.StudentId,
                candidate.StudentSubjectId,
                candidate.ExistingLessonId,
                candidate.Date));
        }

        var sameDaySlots = alreadyPlacedSlots
            .Where(s => s.Date == candidate.Date)
            .ToList();

        var projectedDayMinutes = sameDaySlots.Sum(s => Math.Max(0, s.DurationMinutes)) + Math.Max(0, candidate.DurationMinutes);
        if (context.MaxDailyTeachingMinutes > 0 && projectedDayMinutes > context.MaxDailyTeachingMinutes)
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.MaxDailyTeachingMinutesExceeded,
                $"{candidate.Date:dd.MM.yyyy} tarihinde günlük maksimum ders süresi ({context.MaxDailyTeachingMinutes} dk) aşılıyor.",
                candidate.StudentId,
                candidate.StudentSubjectId,
                candidate.ExistingLessonId,
                candidate.Date));
        }

        foreach (var existing in sameDaySlots)
        {
            if (candidate.StartLocalTime < existing.EndLocalTime && existing.StartLocalTime < candidate.EndLocalTime)
            {
                violations.Add(new ScheduleConstraintViolation(
                    ScheduleViolationCode.TeacherTimeOverlap,
                    $"{candidate.Date:dd.MM.yyyy} {candidate.StartLocalTime:HH\\:mm}–{candidate.EndLocalTime:HH\\:mm} aralığı mevcut bir dersle çakışıyor.",
                    candidate.StudentId,
                    candidate.StudentSubjectId,
                    candidate.ExistingLessonId,
                    candidate.Date));
                continue;
            }

            var gap = candidate.StartLocalTime >= existing.EndLocalTime
                ? (int)(candidate.StartLocalTime.ToTimeSpan() - existing.EndLocalTime.ToTimeSpan()).TotalMinutes
                : (int)(existing.StartLocalTime.ToTimeSpan() - candidate.EndLocalTime.ToTimeSpan()).TotalMinutes;

            if (gap < context.MinimumBreakMinutes)
            {
                violations.Add(new ScheduleConstraintViolation(
                    ScheduleViolationCode.MinimumBreakViolated,
                    $"{candidate.Date:dd.MM.yyyy} tarihinde minimum {context.MinimumBreakMinutes} dk mola kuralı ihlal ediliyor.",
                    candidate.StudentId,
                    candidate.StudentSubjectId,
                    candidate.ExistingLessonId,
                    candidate.Date));
            }
        }

        return new ScheduleValidationResult(violations.Count == 0, violations);
    }

    public ScheduleSoftScore ComputeSoftScore(
        AutoScheduleContextInput context,
        IReadOnlyList<ProposedLessonSlot> proposedSlots)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(proposedSlots);

        if (proposedSlots.Count == 0)
        {
            return new ScheduleSoftScore(0, 0, 0, 0);
        }

        var totalIdleGapMinutes = 0;
        var dailyMinutes = new List<int>();

        foreach (var dayGroup in proposedSlots.GroupBy(s => s.Date))
        {
            var ordered = dayGroup.OrderBy(s => s.StartLocalTime).ToList();
            dailyMinutes.Add(ordered.Sum(s => Math.Max(0, s.DurationMinutes)));

            for (var i = 0; i < ordered.Count - 1; i++)
            {
                var gap = (int)(ordered[i + 1].StartLocalTime.ToTimeSpan() - ordered[i].EndLocalTime.ToTimeSpan()).TotalMinutes;
                var excessGap = Math.Max(0, gap - context.MinimumBreakMinutes);
                totalIdleGapMinutes += excessGap;
            }
        }

        var activeDays = dailyMinutes.Count;
        var spread = dailyMinutes.Count > 1 ? dailyMinutes.Max() - dailyMinutes.Min() : 0;

        // Yüksek puan = daha iyi plan:
        // - Her yerleştirilen ders için +1000 taban puan
        // - Gün içi gereksiz boşluk (minimum mola fazlası) dakika başına -2 ceza
        // - Günlük yük dengesizliği (en yoğun gün - en hafif gün) dakika başına -1 ceza
        var score = (proposedSlots.Count * 1000) - (totalIdleGapMinutes * 2) - spread;

        return new ScheduleSoftScore(
            TotalScore: score,
            TotalIdleGapMinutes: totalIdleGapMinutes,
            ActiveTeachingDays: activeDays,
            MaxDailySpreadMinutes: spread);
    }

    private static Dictionary<int, (int StudentId, int SubjectId)> BuildValidStudentSubjectMap(AutoScheduleContextInput context)
    {
        var map = new Dictionary<int, (int StudentId, int SubjectId)>();
        foreach (var d in context.Demands)
        {
            map[d.StudentSubjectId] = (d.StudentId, d.SubjectId);
        }

        foreach (var e in context.ExistingLessons)
        {
            map.TryAdd(e.StudentSubjectId, (e.StudentId, e.SubjectId));
        }

        return map;
    }

    private static void ValidateSingleSlotBasics(
        AutoScheduleContextInput context,
        Dictionary<int, (int StudentId, int SubjectId)> validStudentSubjectMap,
        ProposedLessonSlot slot,
        bool isUnchangedFixed,
        List<ScheduleConstraintViolation> violations)
    {
        // Kural 1: Yalnızca seçilen tek hafta sınırları içinde kalma
        if (slot.Date < context.WeekStartDate || slot.Date > context.WeekEndDate)
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.OutsideTargetWeek,
                $"Ders tarihi ({slot.Date:dd.MM.yyyy}) seçilen hafta sınırları ({context.WeekStartDate:dd.MM.yyyy}–{context.WeekEndDate:dd.MM.yyyy}) dışında.",
                slot.StudentId,
                slot.StudentSubjectId,
                slot.ExistingLessonId,
                slot.Date));
        }

        // Kural 6: Geçerli süre ve StudentSubject ilişkisi
        if (slot.EndLocalTime <= slot.StartLocalTime || slot.DurationMinutes < MinLessonDurationMinutes)
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.InvalidDurationOrTimeRange,
                $"Geçersiz ders saat aralığı: {slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm}.",
                slot.StudentId,
                slot.StudentSubjectId,
                slot.ExistingLessonId,
                slot.Date));
        }

        if (!validStudentSubjectMap.TryGetValue(slot.StudentSubjectId, out var expectedPair) ||
            expectedPair.StudentId != slot.StudentId ||
            expectedPair.SubjectId != slot.SubjectId)
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.InvalidStudentSubjectLink,
                $"Ders oturumu geçerli ve tekil bir öğrenci–ders türü ilişkisine (StudentSubjectId={slot.StudentSubjectId}) bağlı olmalıdır.",
                slot.StudentId,
                slot.StudentSubjectId,
                slot.ExistingLessonId,
                slot.Date));
        }

        // Sabit ve değiştirilmemiş mevcut dersler müsaitlik değişikliğinden dolayı reddedilmez; yalnızca yeni/taşınan dersler müsaitliğe tabidir
        if (isUnchangedFixed)
        {
            return;
        }

        // Kural 2: Öğretmen müsaitlik penceresi içinde kalma
        if (!IsCoveredByWindows(context.TeacherWindows, slot.Date, slot.StartLocalTime, slot.EndLocalTime))
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.OutsideTeacherAvailability,
                $"{slot.Date:dd.MM.yyyy} {slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm} aralığı öğretmenin çalışma saatleri dışında.",
                slot.StudentId,
                slot.StudentSubjectId,
                slot.ExistingLessonId,
                slot.Date));
        }

        // Kural 2: Öğrenci müsaitlik penceresi içinde kalma
        context.StudentWindowsByStudentId.TryGetValue(slot.StudentId, out var studentWindows);
        if (studentWindows is null || !IsCoveredByWindows(studentWindows, slot.Date, slot.StartLocalTime, slot.EndLocalTime))
        {
            violations.Add(new ScheduleConstraintViolation(
                ScheduleViolationCode.OutsideStudentAvailability,
                $"{slot.Date:dd.MM.yyyy} {slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm} aralığı öğrencinin müsaitlik saatleri dışında.",
                slot.StudentId,
                slot.StudentSubjectId,
                slot.ExistingLessonId,
                slot.Date));
        }
    }

    private static bool IsCoveredByWindows(
        IReadOnlyList<EffectiveTimeWindow> windows,
        DateOnly date,
        TimeOnly start,
        TimeOnly end) =>
        windows.Any(w => w.Date == date && w.StartLocalTime <= start && w.EndLocalTime >= end);
}

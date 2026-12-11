using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Scheduling;

/// <summary>
/// MRV (Minimum Remaining Values) + sınırlı backtracking/branch-and-bound tabanlı tek haftalık
/// otomatik ders programı çözücüsü (docs/06-otomatik-programlama.md, Faz 35).
/// </summary>
public class WeeklyScheduleSolver : IWeeklyScheduleSolver
{
    private readonly IScheduleRuleValidator _ruleValidator;

    public WeeklyScheduleSolver(IScheduleRuleValidator ruleValidator)
    {
        _ruleValidator = ruleValidator;
    }

    public WeeklyScheduleSolveResult Solve(
        AutoScheduleContextInput context,
        WeeklyScheduleSolveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var opts = options ?? new WeeklyScheduleSolveOptions();
        var stepMinutes = Math.Clamp(opts.SlotStepMinutes, 5, 60);
        var maxNodes = Math.Clamp(opts.MaxSearchNodes, 50, 20000);
        var variantIndex = Math.Max(0, opts.VariantIndex);

        // 1) Sabit veya finans/yoklama nedeniyle kilitli mevcut dersler başlangıçta rezerve edilir (FR-093)
        var fixedSlots = context.ExistingLessons
            .Where(l => l.IsEffectivelyFixed)
            .OrderBy(l => l.Date)
            .ThenBy(l => l.StartLocalTime)
            .ThenBy(l => l.LessonId)
            .Select(l => new ProposedLessonSlot(
                StudentSubjectId: l.StudentSubjectId,
                StudentId: l.StudentId,
                SubjectId: l.SubjectId,
                Date: l.Date,
                StartLocalTime: l.StartLocalTime,
                EndLocalTime: l.EndLocalTime,
                ExistingLessonId: l.LessonId,
                IsFixed: true))
            .ToList();

        // 2) Yerleştirilecek tekil ders oturumu görevleri (taşınabilir mevcut dersler + eksik yeni hedefler)
        var tasks = _ruleValidator.BuildSchedulingTasks(context);

        // 3) Her görev için öğretmen ∩ öğrenci ortak uygunluk pencerelerinden geçerli aday slotları üret
        var candidatesByTask = new Dictionary<string, List<ProposedLessonSlot>>(StringComparer.Ordinal);
        var rawIntersectionCountByTask = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var task in tasks)
        {
            var commonWindows = ComputeCommonWindows(context, task.StudentId);
            rawIntersectionCountByTask[task.TaskKey] = commonWindows.Count;

            var candidates = GenerateCandidateSlotsForTask(context, task, commonWindows, fixedSlots, stepMinutes);
            candidates = OrderCandidatesForVariant(candidates, variantIndex, task.TaskKey);
            candidatesByTask[task.TaskKey] = candidates;
        }

        // 4) MRV (en az adayı olan görev önce) sıralaması — hiç adayı olmayanları sona ayır (kısmi çözüm için)
        var solvableTasks = tasks
            .Where(t => candidatesByTask[t.TaskKey].Count > 0)
            .OrderBy(t => candidatesByTask[t.TaskKey].Count)
            .ThenByDescending(t => t.DurationMinutes)
            .ThenBy(t => t.TaskKey, StringComparer.Ordinal)
            .ToList();

        var impossibleTasks = tasks
            .Where(t => candidatesByTask[t.TaskKey].Count == 0)
            .ToList();

        // 5) Sınırlı Backtracking / Branch-and-Bound araması
        var bestPlaced = new List<ProposedLessonSlot>(fixedSlots);
        var bestUnscheduled = new List<LessonDemandTask>(solvableTasks);
        var bestScore = _ruleValidator.ComputeSoftScore(context, bestPlaced);
        var exploredNodes = 0;

        var currentPlaced = new List<ProposedLessonSlot>(fixedSlots);
        var currentSkipped = new List<LessonDemandTask>();

        void Search(int index)
        {
            if (exploredNodes >= maxNodes)
            {
                return;
            }

            exploredNodes++;

            // Üst sınır (branch-and-bound) budaması: kalan tüm görevleri yerleştirsek bile mevcut en iyi yerleşim sayısını geçemiyorsak
            // (veya eşitlenebilecekse devam et, kesinlikle az kalacaksa erken kes)
            var remainingTasks = solvableTasks.Count - index;
            var placedNewCount = currentPlaced.Count - fixedSlots.Count;
            var bestNewCount = bestPlaced.Count - fixedSlots.Count;

            if (placedNewCount + remainingTasks < bestNewCount)
            {
                return;
            }

            if (index == solvableTasks.Count)
            {
                var score = _ruleValidator.ComputeSoftScore(context, currentPlaced);
                var isBetter =
                    placedNewCount > bestNewCount ||
                    (placedNewCount == bestNewCount && score.TotalScore > bestScore.TotalScore);

                if (isBetter)
                {
                    bestPlaced = new List<ProposedLessonSlot>(currentPlaced);
                    bestUnscheduled = new List<LessonDemandTask>(currentSkipped);
                    bestScore = score;
                }

                return;
            }

            var task = solvableTasks[index];
            var candidates = candidatesByTask[task.TaskKey];
            var placedAnyForTask = false;

            // Aynı gün içinde boşlukları azaltmak için adayları mevcut yerleşimlere göre dinamik önceliklendir
            var orderedCandidates = PrioritizeCandidatesByProximity(candidates, currentPlaced, context.MinimumBreakMinutes, variantIndex);

            foreach (var candidate in orderedCandidates)
            {
                if (exploredNodes >= maxNodes)
                {
                    break;
                }

                var check = _ruleValidator.ValidateCandidatePlacement(context, currentPlaced, candidate);
                if (!check.IsValid)
                {
                    continue;
                }

                placedAnyForTask = true;
                currentPlaced.Add(candidate);
                Search(index + 1);
                currentPlaced.RemoveAt(currentPlaced.Count - 1);
            }

            // Kısmi çözüm dalı: yalnızca bu görev hiç yerleşemediyse veya tam çözüm henüz bulunamadıysa atlama dalını dene
            if (!placedAnyForTask || bestNewCount < solvableTasks.Count)
            {
                currentSkipped.Add(task);
                Search(index + 1);
                currentSkipped.RemoveAt(currentSkipped.Count - 1);
            }
        }

        if (solvableTasks.Count > 0)
        {
            Search(0);
        }

        // 6) Sonuçları kronolojik sırala, yerleştirilemeyen görevlerin anlaşılır gerekçelerini üret ve tam doğrulama yap
        var orderedFinalSlots = bestPlaced
            .OrderBy(s => s.Date)
            .ThenBy(s => s.StartLocalTime)
            .ThenBy(s => s.StudentSubjectId)
            .ToList();

        var allUnscheduled = impossibleTasks
            .Concat(bestUnscheduled)
            .Select(task => new UnscheduledTaskReport(
                task,
                DiagnoseUnscheduledReason(context, task, rawIntersectionCountByTask[task.TaskKey], orderedFinalSlots)))
            .ToList();

        var finalValidation = _ruleValidator.ValidatePlan(context, orderedFinalSlots);
        var finalScore = _ruleValidator.ComputeSoftScore(context, orderedFinalSlots);

        return new WeeklyScheduleSolveResult(
            WeekStartDate: context.WeekStartDate,
            ProposedSlots: orderedFinalSlots,
            UnscheduledTasks: allUnscheduled,
            SoftScore: finalScore,
            Validation: finalValidation,
            ExploredSearchNodes: exploredNodes);
    }

    private static List<EffectiveTimeWindow> ComputeCommonWindows(
        AutoScheduleContextInput context,
        int studentId)
    {
        if (!context.StudentWindowsByStudentId.TryGetValue(studentId, out var studentWindows) ||
            studentWindows.Count == 0 ||
            context.TeacherWindows.Count == 0)
        {
            return new List<EffectiveTimeWindow>();
        }

        var intersections = new List<EffectiveTimeWindow>();

        foreach (var tw in context.TeacherWindows)
        {
            if (tw.Date < context.WeekStartDate || tw.Date > context.WeekEndDate)
            {
                continue;
            }

            foreach (var sw in studentWindows.Where(w => w.Date == tw.Date))
            {
                var start = tw.StartLocalTime > sw.StartLocalTime ? tw.StartLocalTime : sw.StartLocalTime;
                var end = tw.EndLocalTime < sw.EndLocalTime ? tw.EndLocalTime : sw.EndLocalTime;
                if (end > start)
                {
                    intersections.Add(new EffectiveTimeWindow(tw.Date, start, end));
                }
            }
        }

        return intersections
            .OrderBy(w => w.Date)
            .ThenBy(w => w.StartLocalTime)
            .ToList();
    }

    private List<ProposedLessonSlot> GenerateCandidateSlotsForTask(
        AutoScheduleContextInput context,
        LessonDemandTask task,
        List<EffectiveTimeWindow> commonWindows,
        List<ProposedLessonSlot> fixedSlots,
        int stepMinutes)
    {
        var candidates = new List<ProposedLessonSlot>();
        var duration = TimeSpan.FromMinutes(task.DurationMinutes);
        var step = TimeSpan.FromMinutes(stepMinutes);

        foreach (var window in commonWindows)
        {
            if (window.DurationMinutes < task.DurationMinutes)
            {
                continue;
            }

            var currentStartSpan = window.StartLocalTime.ToTimeSpan();
            var windowEndSpan = window.EndLocalTime.ToTimeSpan();

            while (currentStartSpan + duration <= windowEndSpan)
            {
                var start = TimeOnly.FromTimeSpan(currentStartSpan);
                var end = TimeOnly.FromTimeSpan(currentStartSpan + duration);

                var candidate = new ProposedLessonSlot(
                    StudentSubjectId: task.StudentSubjectId,
                    StudentId: task.StudentId,
                    SubjectId: task.SubjectId,
                    Date: window.Date,
                    StartLocalTime: start,
                    EndLocalTime: end,
                    ExistingLessonId: task.ExistingLessonId,
                    IsFixed: false);

                // Sabit dersler ve temel kurallara uymayan adayları baştan ele
                if (_ruleValidator.ValidateCandidatePlacement(context, fixedSlots, candidate).IsValid)
                {
                    candidates.Add(candidate);
                }

                currentStartSpan += step;
            }
        }

        return candidates;
    }

    private static List<ProposedLessonSlot> OrderCandidatesForVariant(
        List<ProposedLessonSlot> candidates,
        int variantIndex,
        string taskKey)
    {
        if (variantIndex == 0 || candidates.Count <= 1)
        {
            return candidates;
        }

        // Alternatif program istendiğinde deterministik rotasyon ile farklı geçerli yerleşimleri önceliklendir (FR-099)
        var offset = (variantIndex * 3 + Math.Abs(StringComparer.Ordinal.GetHashCode(taskKey))) % candidates.Count;
        return candidates.Skip(offset).Concat(candidates.Take(offset)).ToList();
    }

    private static List<ProposedLessonSlot> PrioritizeCandidatesByProximity(
        List<ProposedLessonSlot> candidates,
        List<ProposedLessonSlot> placedSlots,
        int minBreakMinutes,
        int variantIndex)
    {
        if (variantIndex > 0 || placedSlots.Count == 0 || candidates.Count <= 1)
        {
            return candidates;
        }

        // Aynı günde yerleşmiş derslere minimum mola kadar bitişik adayları öne alarak gün içi boşlukları azalt (FR-095)
        return candidates
            .OrderBy(c => ComputeCandidateProximityPenalty(c, placedSlots, minBreakMinutes))
            .ThenBy(c => c.Date)
            .ThenBy(c => c.StartLocalTime)
            .ToList();
    }

    private static int ComputeCandidateProximityPenalty(
        ProposedLessonSlot candidate,
        List<ProposedLessonSlot> placedSlots,
        int minBreakMinutes)
    {
        var sameDay = placedSlots.Where(s => s.Date == candidate.Date).ToList();
        if (sameDay.Count == 0)
        {
            return 60; // Boş güne başlangıç orta öncelikli
        }

        var minExcessGap = int.MaxValue;
        foreach (var existing in sameDay)
        {
            var gap = candidate.StartLocalTime >= existing.EndLocalTime
                ? (int)(candidate.StartLocalTime.ToTimeSpan() - existing.EndLocalTime.ToTimeSpan()).TotalMinutes
                : (int)(existing.StartLocalTime.ToTimeSpan() - candidate.EndLocalTime.ToTimeSpan()).TotalMinutes;

            var excess = Math.Max(0, gap - minBreakMinutes);
            if (excess < minExcessGap)
            {
                minExcessGap = excess;
            }
        }

        return minExcessGap;
    }

    private static string DiagnoseUnscheduledReason(
        AutoScheduleContextInput context,
        LessonDemandTask task,
        int commonWindowCount,
        List<ProposedLessonSlot> finalPlaced)
    {
        if (context.TeacherWindows.Count == 0)
        {
            return "Öğretmen için bu haftada tanımlı çalışma saati bulunmuyor.";
        }

        if (!context.StudentWindowsByStudentId.TryGetValue(task.StudentId, out var studentWindows) ||
            studentWindows.Count == 0)
        {
            return $"{task.StudentFullName} için bu haftada tanımlı müsaitlik saati bulunmuyor.";
        }

        if (commonWindowCount == 0)
        {
            return $"{task.StudentFullName} ile öğretmen arasında bu haftada ortak müsait zaman aralığı bulunamadı.";
        }

        var hasLongEnoughCommonWindow = ComputeCommonWindows(context, task.StudentId)
            .Any(w => w.DurationMinutes >= task.DurationMinutes);

        if (!hasLongEnoughCommonWindow)
        {
            return $"Ortak müsaitlik aralıkları {task.DurationMinutes} dakikalık {task.SubjectName} dersi için yeterince uzun değil.";
        }

        var commonDays = ComputeCommonWindows(context, task.StudentId)
            .Select(w => w.Date)
            .Distinct()
            .ToList();

        if (context.MaxDailyTeachingMinutes > 0 &&
            commonDays.All(day =>
                finalPlaced.Where(s => s.Date == day).Sum(s => s.DurationMinutes) + task.DurationMinutes > context.MaxDailyTeachingMinutes))
        {
            return $"Ortak müsait günlerde öğretmenin günlük maksimum ders süresi ({context.MaxDailyTeachingMinutes} dk) dolduğu için yerleştirilemedi.";
        }

        return $"Sabit/yerleşen derslerle çakışma veya minimum {context.MinimumBreakMinutes} dk mola kuralı nedeniyle uygun boş aralık kalmadı.";
    }
}

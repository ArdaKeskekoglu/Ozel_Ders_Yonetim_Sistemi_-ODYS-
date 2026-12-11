using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services.Scheduling;

/// <summary>
/// Gerçek EF Core verileriyle sabit/değiştirilebilir (ve finans/yoklama kilitli) dersleri ayırt eden,
/// öğretmen &amp; öğrenci efektif müsaitliklerini hazırlayan ve IWeeklyScheduleSolver'ı çalıştıran orkestratör
/// (FR-008, FR-084..FR-095, Faz 36).
/// </summary>
public class AutoScheduleOrchestrator : IAutoScheduleOrchestrator
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IStudentAvailabilityService _studentAvailabilityService;
    private readonly IWeeklyScheduleSolver _solver;
    private readonly TimeZoneInfo _timeZone;

    public AutoScheduleOrchestrator(
        ApplicationDbContext dbContext,
        IStudentAvailabilityService studentAvailabilityService,
        IWeeklyScheduleSolver solver,
        TimeZoneInfo? timeZone = null)
    {
        _dbContext = dbContext;
        _studentAvailabilityService = studentAvailabilityService;
        _solver = solver;
        _timeZone = timeZone ?? ResolveTurkeyTimeZone();
    }

    public async Task<AutoScheduleWeekSetupViewModel> PrepareWeekSetupAsync(
        string teacherId,
        DateOnly referenceDate,
        CancellationToken cancellationToken = default)
    {
        EnsureTeacherId(teacherId);

        var weekStart = NormalizeToMonday(referenceDate);
        var weekEnd = weekStart.AddDays(6);

        var settings = await _dbContext.TeacherSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(ts => ts.TeacherId == teacherId, cancellationToken);

        var teacherWindows = await GetTeacherEffectiveWeeklyWindowsAsync(teacherId, weekStart, cancellationToken);

        var activeStudentSubjects = await _dbContext.StudentSubjects
            .AsNoTracking()
            .Include(ss => ss.Student)
            .Include(ss => ss.Subject)
            .Where(ss =>
                ss.IsActive &&
                ss.Student != null &&
                !ss.Student.IsArchived &&
                ss.Student.TeacherId == teacherId &&
                ss.Subject != null &&
                !ss.Subject.IsArchived)
            .OrderBy(ss => ss.Student!.FirstName)
            .ThenBy(ss => ss.Student!.LastName)
            .ThenBy(ss => ss.Subject!.Name)
            .ToListAsync(cancellationToken);

        var studentIds = activeStudentSubjects.Select(ss => ss.StudentId).Distinct().ToList();
        var studentHasAvailability = new Dictionary<int, bool>();
        foreach (var studentId in studentIds)
        {
            var windows = await _studentAvailabilityService.GetEffectiveWeeklyWindowsAsync(
                teacherId,
                studentId,
                weekStart,
                cancellationToken);
            studentHasAvailability[studentId] = windows.Count > 0;
        }

        var demands = activeStudentSubjects
            .Select(ss => new SelectableStudentSubjectDemandItem(
                StudentSubjectId: ss.Id,
                StudentId: ss.StudentId,
                SubjectId: ss.SubjectId,
                StudentFullName: ss.Student!.FullName,
                SubjectName: ss.Subject!.Name,
                WeeklyTargetCount: ss.WeeklyTargetCount,
                DefaultDurationMinutes: ss.DefaultDurationMinutes,
                HasStudentAvailability: studentHasAvailability.TryGetValue(ss.StudentId, out var hasAvail) && hasAvail))
            .ToList();

        var existingEntities = await LoadExistingWeekLessonsAsync(teacherId, weekStart, weekEnd, cancellationToken);
        var existingItems = existingEntities
            .Select(l =>
            {
                var (localDate, localStart, localEnd) = ConvertLessonUtcToLocal(l);
                var (isLocked, lockReason) = EvaluateLessonLock(l);
                return new SelectableExistingLessonItem(
                    LessonId: l.Id,
                    StudentSubjectId: l.StudentSubjectId,
                    StudentId: l.StudentSubject!.StudentId,
                    SubjectId: l.StudentSubject.SubjectId,
                    StudentFullName: l.StudentSubject.Student!.FullName,
                    SubjectName: l.StudentSubject.Subject!.Name,
                    Date: localDate,
                    StartLocalTime: localStart,
                    EndLocalTime: localEnd,
                    IsLockedByFinanceOrAttendance: isLocked,
                    LockReason: lockReason,
                    DefaultMode: ExistingLessonSchedulingMode.Fixed);
            })
            .OrderBy(x => x.Date)
            .ThenBy(x => x.StartLocalTime)
            .ThenBy(x => x.LessonId)
            .ToList();

        return new AutoScheduleWeekSetupViewModel(
            WeekStartDate: weekStart,
            WeekEndDate: weekEnd,
            MinimumBreakMinutes: settings?.MinimumBreakMinutes ?? 15,
            MaxDailyTeachingMinutes: settings?.MaxDailyTeachingMinutes ?? 360,
            HasTeacherAvailability: teacherWindows.Count > 0,
            Demands: demands,
            ExistingLessons: existingItems);
    }

    public async Task<AutoScheduleProposalResult> GenerateProposalAsync(
        string teacherId,
        AutoScheduleGenerateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureTeacherId(teacherId);

        var weekStart = NormalizeToMonday(request.WeekStartDate);
        var weekEnd = weekStart.AddDays(6);

        var settings = await _dbContext.TeacherSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(ts => ts.TeacherId == teacherId, cancellationToken);

        var minBreakMinutes = settings?.MinimumBreakMinutes ?? 15;
        var maxDailyTeachingMinutes = settings?.MaxDailyTeachingMinutes ?? 360;

        var teacherWindows = await GetTeacherEffectiveWeeklyWindowsAsync(teacherId, weekStart, cancellationToken);

        // Aktif StudentSubject hedefleri (yalnızca öğretmene ait olanlar)
        var demandQuery = _dbContext.StudentSubjects
            .AsNoTracking()
            .Include(ss => ss.Student)
            .Include(ss => ss.Subject)
            .Where(ss =>
                ss.IsActive &&
                ss.Student != null &&
                !ss.Student.IsArchived &&
                ss.Student.TeacherId == teacherId &&
                ss.Subject != null &&
                !ss.Subject.IsArchived);

        if (request.SelectedStudentSubjectIds is not null)
        {
            var selectedSet = request.SelectedStudentSubjectIds.ToHashSet();
            demandQuery = demandQuery.Where(ss => selectedSet.Contains(ss.Id));
        }

        var selectedStudentSubjects = await demandQuery
            .OrderBy(ss => ss.StudentId)
            .ThenBy(ss => ss.Id)
            .ToListAsync(cancellationToken);

        var demands = selectedStudentSubjects
            .Select(ss => new StudentSubjectDemandInput(
                StudentSubjectId: ss.Id,
                StudentId: ss.StudentId,
                SubjectId: ss.SubjectId,
                StudentFullName: ss.Student!.FullName,
                SubjectName: ss.Subject!.Name,
                WeeklyTargetCount: ss.WeeklyTargetCount,
                DefaultDurationMinutes: ss.DefaultDurationMinutes))
            .ToList();

        // Mevcut haftalık dersler — kilitli dersler Movable istense bile daima Fixed kalır (Kural 8, FR-093)
        var movableSet = request.MovableLessonIds?.ToHashSet() ?? new HashSet<int>();
        var existingEntities = await LoadExistingWeekLessonsAsync(teacherId, weekStart, weekEnd, cancellationToken);

        var existingInputs = existingEntities
            .Select(l =>
            {
                var (localDate, localStart, localEnd) = ConvertLessonUtcToLocal(l);
                var (isLocked, _) = EvaluateLessonLock(l);
                var mode = !isLocked && movableSet.Contains(l.Id)
                    ? ExistingLessonSchedulingMode.Movable
                    : ExistingLessonSchedulingMode.Fixed;

                return new ExistingWeekLessonInput(
                    LessonId: l.Id,
                    StudentSubjectId: l.StudentSubjectId,
                    StudentId: l.StudentSubject!.StudentId,
                    SubjectId: l.StudentSubject.SubjectId,
                    StudentFullName: l.StudentSubject.Student!.FullName,
                    SubjectName: l.StudentSubject.Subject!.Name,
                    Date: localDate,
                    StartLocalTime: localStart,
                    EndLocalTime: localEnd,
                    Mode: mode,
                    IsLockedByFinanceOrAttendance: isLocked);
            })
            .OrderBy(e => e.Date)
            .ThenBy(e => e.StartLocalTime)
            .ThenBy(e => e.LessonId)
            .ToList();

        // Öğrenci efektif müsaitlik pencereleri (hem talepler hem taşınabilir mevcut derslerin öğrencileri için)
        var allRelevantStudentIds = demands.Select(d => d.StudentId)
            .Concat(existingInputs.Select(e => e.StudentId))
            .Distinct()
            .ToList();

        var studentWindowsMap = new Dictionary<int, IReadOnlyList<EffectiveTimeWindow>>();
        foreach (var studentId in allRelevantStudentIds)
        {
            var windows = await _studentAvailabilityService.GetEffectiveWeeklyWindowsAsync(
                teacherId,
                studentId,
                weekStart,
                cancellationToken);
            studentWindowsMap[studentId] = windows;
        }

        var context = new AutoScheduleContextInput(
            TeacherId: teacherId,
            WeekStartDate: weekStart,
            MinimumBreakMinutes: minBreakMinutes,
            MaxDailyTeachingMinutes: maxDailyTeachingMinutes,
            TeacherWindows: teacherWindows,
            StudentWindowsByStudentId: studentWindowsMap,
            Demands: demands,
            ExistingLessons: existingInputs);

        var solveOptions = new WeeklyScheduleSolveOptions(
            SlotStepMinutes: request.SlotStepMinutes,
            VariantIndex: request.VariantIndex);

        var solveResult = _solver.Solve(context, solveOptions);

        // Sabit, taşınan ve yeni önerilen dersleri ayır (önceki -> yeni zaman karşılaştırması ile)
        var existingById = existingInputs.ToDictionary(e => e.LessonId);
        var fixedSlots = new List<ProposedLessonSlot>();
        var newSlots = new List<ProposedLessonSlot>();
        var movedComparisons = new List<MovedLessonComparison>();

        foreach (var slot in solveResult.ProposedSlots)
        {
            if (slot.IsFixed)
            {
                fixedSlots.Add(slot);
            }
            else if (slot.ExistingLessonId.HasValue && existingById.TryGetValue(slot.ExistingLessonId.Value, out var orig))
            {
                movedComparisons.Add(new MovedLessonComparison(
                    ExistingLessonId: orig.LessonId,
                    StudentSubjectId: orig.StudentSubjectId,
                    StudentFullName: orig.StudentFullName,
                    SubjectName: orig.SubjectName,
                    OriginalDate: orig.Date,
                    OriginalStartLocalTime: orig.StartLocalTime,
                    OriginalEndLocalTime: orig.EndLocalTime,
                    ProposedDate: slot.Date,
                    ProposedStartLocalTime: slot.StartLocalTime,
                    ProposedEndLocalTime: slot.EndLocalTime));
            }
            else
            {
                newSlots.Add(slot);
            }
        }

        var fingerprint = ComputeInputFingerprint(context);

        return new AutoScheduleProposalResult(
            WeekStartDate: weekStart,
            WeekEndDate: weekEnd,
            InputFingerprint: fingerprint,
            Context: context,
            SolveResult: solveResult,
            MovedLessons: movedComparisons,
            NewLessons: newSlots,
            FixedLessons: fixedSlots);
    }

    public async Task<IReadOnlyList<EffectiveTimeWindow>> GetTeacherEffectiveWeeklyWindowsAsync(
        string teacherId,
        DateOnly weekStartDate,
        CancellationToken cancellationToken = default)
    {
        EnsureTeacherId(teacherId);

        var weekStart = NormalizeToMonday(weekStartDate);
        var weekEnd = weekStart.AddDays(6);

        var regularSlots = await _dbContext.TeacherAvailabilities
            .AsNoTracking()
            .Where(ta => ta.TeacherId == teacherId)
            .OrderBy(ta => ta.StartLocalTime)
            .ToListAsync(cancellationToken);

        var weekExceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae =>
                ae.TeacherId == teacherId &&
                ae.StudentId == null &&
                ae.Date >= weekStart &&
                ae.Date <= weekEnd)
            .ToListAsync(cancellationToken);

        var result = new List<EffectiveTimeWindow>();

        for (var offset = 0; offset < 7; offset++)
        {
            var date = weekStart.AddDays(offset);
            var dayExceptions = weekExceptions.Where(e => e.Date == date).ToList();

            if (dayExceptions.Any(e => !e.IsAvailable && !e.StartLocalTime.HasValue && !e.EndLocalTime.HasValue))
            {
                continue;
            }

            var intervals = regularSlots
                .Where(s => s.DayOfWeek == date.DayOfWeek)
                .Select(s => (Start: s.StartLocalTime, End: s.EndLocalTime))
                .ToList();

            foreach (var block in dayExceptions.Where(e => !e.IsAvailable && e.StartLocalTime.HasValue && e.EndLocalTime.HasValue))
            {
                intervals = SubtractInterval(intervals, block.StartLocalTime!.Value, block.EndLocalTime!.Value);
            }

            foreach (var extra in dayExceptions.Where(e => e.IsAvailable && e.StartLocalTime.HasValue && e.EndLocalTime.HasValue))
            {
                intervals.Add((extra.StartLocalTime!.Value, extra.EndLocalTime!.Value));
            }

            foreach (var (start, end) in MergeIntervals(intervals))
            {
                result.Add(new EffectiveTimeWindow(date, start, end));
            }
        }

        return result;
    }

    public static DateOnly NormalizeToMonday(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return date.AddDays(-diff);
    }

    public static (bool IsLocked, string? Reason) EvaluateLessonLock(Lesson lesson)
    {
        if (lesson.Status == LessonStatus.Completed)
        {
            return (true, "Tamamlanmış ders otomatik taşınamaz.");
        }

        if (lesson.AttendanceStatus != LessonAttendanceStatus.Pending)
        {
            return (true, "Yoklaması girilmiş ders otomatik taşınamaz.");
        }

        if (lesson.Charge is not null && lesson.Charge.State == LessonChargeState.Active)
        {
            var hasActivePayment = lesson.Charge.PaymentAllocations
                .Any(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue);

            return hasActivePayment
                ? (true, "Ödeme alınmış ders otomatik taşınamaz.")
                : (true, "Ücret tahakkuku oluşmuş ders otomatik taşınamaz.");
        }

        return (false, null);
    }

    private async Task<List<Lesson>> LoadExistingWeekLessonsAsync(
        string teacherId,
        DateOnly weekStart,
        DateOnly weekEnd,
        CancellationToken cancellationToken)
    {
        var localStart = weekStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEndExclusive = weekEnd.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, _timeZone);
        var utcEndExclusive = TimeZoneInfo.ConvertTimeToUtc(localEndExclusive, _timeZone);

        return await _dbContext.Lessons
            .AsNoTracking()
            .Include(l => l.StudentSubject)
            .ThenInclude(ss => ss!.Student)
            .Include(l => l.StudentSubject)
            .ThenInclude(ss => ss!.Subject)
            .Include(l => l.Charge)
            .ThenInclude(c => c!.PaymentAllocations)
            .ThenInclude(pa => pa.Payment)
            .Where(l =>
                l.StudentSubject != null &&
                l.StudentSubject.Student != null &&
                l.StudentSubject.Student.TeacherId == teacherId &&
                l.Status != LessonStatus.Cancelled &&
                l.Status != LessonStatus.Rescheduled &&
                l.StartUtc >= utcStart &&
                l.StartUtc < utcEndExclusive)
            .OrderBy(l => l.StartUtc)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);
    }

    private (DateOnly Date, TimeOnly Start, TimeOnly End) ConvertLessonUtcToLocal(Lesson lesson)
    {
        var startUtc = DateTime.SpecifyKind(lesson.StartUtc, DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(lesson.EndUtc, DateTimeKind.Utc);

        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(startUtc, _timeZone);
        var endLocal = TimeZoneInfo.ConvertTimeFromUtc(endUtc, _timeZone);

        return (DateOnly.FromDateTime(startLocal), TimeOnly.FromDateTime(startLocal), TimeOnly.FromDateTime(endLocal));
    }

    private static string ComputeInputFingerprint(AutoScheduleContextInput context)
    {
        var sb = new StringBuilder();
        sb.Append(context.TeacherId).Append('|')
            .Append(context.WeekStartDate.ToString("yyyy-MM-dd")).Append('|')
            .Append(context.MinimumBreakMinutes).Append('|')
            .Append(context.MaxDailyTeachingMinutes).Append(';');

        foreach (var tw in context.TeacherWindows)
        {
            sb.Append("TW:").Append(tw.Date.ToString("yyyyMMdd")).Append(':')
                .Append(tw.StartLocalTime.ToString("HHmm")).Append('-')
                .Append(tw.EndLocalTime.ToString("HHmm")).Append(';');
        }

        foreach (var el in context.ExistingLessons)
        {
            sb.Append("EL:").Append(el.LessonId).Append(':')
                .Append(el.Date.ToString("yyyyMMdd")).Append(':')
                .Append(el.StartLocalTime.ToString("HHmm")).Append('-')
                .Append(el.EndLocalTime.ToString("HHmm")).Append(':')
                .Append(el.IsEffectivelyFixed ? 'F' : 'M').Append(';');
        }

        foreach (var d in context.Demands)
        {
            sb.Append("DM:").Append(d.StudentSubjectId).Append(':')
                .Append(d.WeeklyTargetCount).Append('x').Append(d.DefaultDurationMinutes).Append(';');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hashBytes);
    }

    private static List<(TimeOnly Start, TimeOnly End)> SubtractInterval(
        List<(TimeOnly Start, TimeOnly End)> source,
        TimeOnly blockStart,
        TimeOnly blockEnd)
    {
        var updated = new List<(TimeOnly Start, TimeOnly End)>();
        foreach (var (start, end) in source)
        {
            if (blockEnd <= start || blockStart >= end)
            {
                updated.Add((start, end));
                continue;
            }

            if (blockStart > start)
            {
                updated.Add((start, blockStart));
            }

            if (blockEnd < end)
            {
                updated.Add((blockEnd, end));
            }
        }

        return updated;
    }

    private static List<(TimeOnly Start, TimeOnly End)> MergeIntervals(List<(TimeOnly Start, TimeOnly End)> intervals)
    {
        if (intervals.Count <= 1)
        {
            return intervals;
        }

        var ordered = intervals.OrderBy(i => i.Start).ThenBy(i => i.End).ToList();
        var merged = new List<(TimeOnly Start, TimeOnly End)> { ordered[0] };

        for (var i = 1; i < ordered.Count; i++)
        {
            var current = ordered[i];
            var last = merged[^1];
            if (current.Start <= last.End)
            {
                merged[^1] = (last.Start, current.End > last.End ? current.End : last.End);
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
    }

    private static void EnsureTeacherId(string teacherId)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Otomatik programlama için öğretmen oturumu gereklidir.");
        }
    }

    private static TimeZoneInfo ResolveTurkeyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

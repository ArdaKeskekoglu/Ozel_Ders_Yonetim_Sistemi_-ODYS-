using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services;

/// <summary>
/// Öğrenci düzenli müsaitlikleri, güncelleme/silme, tarihe özel geçici istisnalar ve algoritma için
/// efektif haftalık uygunluk hesaplama servisi (FR-008, FR-053..FR-056, Faz 33).
/// </summary>
public class StudentAvailabilityService : IStudentAvailabilityService
{
    private const int MinSlotDurationMinutes = 15;

    private static readonly DayOfWeek[] TurkishWeekOrder =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    private readonly ApplicationDbContext _dbContext;

    public StudentAvailabilityService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<StudentAvailabilityPageViewModel?> GetStudentAvailabilityPageAsync(
        string teacherId,
        int studentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Öğrenci müsaitliklerini görüntülemek için öğretmen oturumu gereklidir.");
        }

        var student = await _dbContext.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == studentId && s.TeacherId == teacherId, cancellationToken);

        if (student is null)
        {
            return null;
        }

        var slots = await _dbContext.StudentAvailabilities
            .AsNoTracking()
            .Where(sa => sa.StudentId == studentId)
            .OrderBy(sa => sa.StartLocalTime)
            .ThenBy(sa => sa.Id)
            .ToListAsync(cancellationToken);

        var exceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae => ae.TeacherId == teacherId && ae.StudentId == studentId)
            .OrderByDescending(ae => ae.Date)
            .ThenBy(ae => ae.StartLocalTime)
            .ThenBy(ae => ae.Id)
            .ToListAsync(cancellationToken);

        var slotsByDay = slots
            .GroupBy(s => s.DayOfWeek)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<StudentAvailabilitySlotItemViewModel>)g
                    .Select(s => new StudentAvailabilitySlotItemViewModel
                    {
                        Id = s.Id,
                        StudentId = s.StudentId,
                        DayOfWeek = s.DayOfWeek,
                        StartLocalTime = s.StartLocalTime,
                        EndLocalTime = s.EndLocalTime
                    })
                    .ToList());

        var days = TurkishWeekOrder
            .Select(day => new StudentDayAvailabilityGroupViewModel
            {
                DayOfWeek = day,
                DayName = TeacherAvailabilityService.GetTurkishDayName(day),
                Slots = slotsByDay.TryGetValue(day, out var daySlots)
                    ? daySlots
                    : Array.Empty<StudentAvailabilitySlotItemViewModel>()
            })
            .ToList();

        var exceptionItems = exceptions
            .Select(e => new TeacherAvailabilityExceptionItemViewModel
            {
                Id = e.Id,
                Date = e.Date,
                IsAvailable = e.IsAvailable,
                StartLocalTime = e.StartLocalTime,
                EndLocalTime = e.EndLocalTime,
                Reason = e.Reason
            })
            .ToList();

        return new StudentAvailabilityPageViewModel
        {
            StudentId = student.Id,
            StudentFullName = student.FullName,
            IsArchived = student.IsArchived,
            Days = days,
            Exceptions = exceptionItems,
            NewSlot = new AddStudentAvailabilitySlotInputViewModel { StudentId = student.Id },
            NewException = new AddStudentAvailabilityExceptionInputViewModel { StudentId = student.Id }
        };
    }

    public async Task<AvailabilityOperationResult> AddWeeklySlotAsync(
        string teacherId,
        AddStudentAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var student = await _dbContext.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == model.StudentId && s.TeacherId == teacherId, cancellationToken);

        if (student is null)
        {
            return Fail("Öğrenci bulunamadı veya hesabınıza ait değil.");
        }

        if (!Enum.IsDefined(model.DayOfWeek))
        {
            return Fail("Geçersiz gün seçimi.");
        }

        var timeValidation = ValidateTimeRange(model.StartLocalTime, model.EndLocalTime);
        if (timeValidation is not null)
        {
            return Fail(timeValidation);
        }

        var existingSlots = await _dbContext.StudentAvailabilities
            .AsNoTracking()
            .Where(sa => sa.StudentId == model.StudentId && sa.DayOfWeek == model.DayOfWeek)
            .ToListAsync(cancellationToken);

        var overlapping = existingSlots.FirstOrDefault(s =>
            s.StartLocalTime < model.EndLocalTime &&
            model.StartLocalTime < s.EndLocalTime);

        if (overlapping is not null)
        {
            return Fail(
                $"{TeacherAvailabilityService.GetTurkishDayName(model.DayOfWeek)} günü için girilen aralık " +
                $"({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm}), mevcut " +
                $"{overlapping.StartLocalTime:HH\\:mm}–{overlapping.EndLocalTime:HH\\:mm} aralığı ile çakışıyor.");
        }

        _dbContext.StudentAvailabilities.Add(new StudentAvailability
        {
            StudentId = model.StudentId,
            DayOfWeek = model.DayOfWeek,
            StartLocalTime = model.StartLocalTime,
            EndLocalTime = model.EndLocalTime
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok(
            $"{student.FullName} için {TeacherAvailabilityService.GetTurkishDayName(model.DayOfWeek)} " +
            $"{model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm} müsaitlik aralığı eklendi.");
    }

    public async Task<AvailabilityOperationResult> UpdateWeeklySlotAsync(
        string teacherId,
        UpdateStudentAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var slot = await _dbContext.StudentAvailabilities
            .Include(sa => sa.Student)
            .FirstOrDefaultAsync(
                sa => sa.Id == model.SlotId &&
                      sa.StudentId == model.StudentId &&
                      sa.Student != null &&
                      sa.Student.TeacherId == teacherId,
                cancellationToken);

        if (slot is null)
        {
            return Fail("Güncellenmek istenen öğrenci müsaitlik aralığı bulunamadı veya hesabınıza ait değil.");
        }

        var timeValidation = ValidateTimeRange(model.StartLocalTime, model.EndLocalTime);
        if (timeValidation is not null)
        {
            return Fail(timeValidation);
        }

        var siblingSlots = await _dbContext.StudentAvailabilities
            .AsNoTracking()
            .Where(sa => sa.StudentId == slot.StudentId && sa.DayOfWeek == slot.DayOfWeek && sa.Id != slot.Id)
            .ToListAsync(cancellationToken);

        var overlapping = siblingSlots.FirstOrDefault(s =>
            s.StartLocalTime < model.EndLocalTime &&
            model.StartLocalTime < s.EndLocalTime);

        if (overlapping is not null)
        {
            return Fail(
                $"{TeacherAvailabilityService.GetTurkishDayName(slot.DayOfWeek)} günü için güncellenen aralık " +
                $"({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm}), mevcut " +
                $"{overlapping.StartLocalTime:HH\\:mm}–{overlapping.EndLocalTime:HH\\:mm} aralığı ile çakışıyor.");
        }

        slot.StartLocalTime = model.StartLocalTime;
        slot.EndLocalTime = model.EndLocalTime;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok(
            $"{TeacherAvailabilityService.GetTurkishDayName(slot.DayOfWeek)} müsaitlik aralığı " +
            $"{slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm} olarak güncellendi.");
    }

    public async Task<AvailabilityOperationResult> DeleteWeeklySlotAsync(
        string teacherId,
        int studentId,
        int slotId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var slot = await _dbContext.StudentAvailabilities
            .Include(sa => sa.Student)
            .FirstOrDefaultAsync(
                sa => sa.Id == slotId &&
                      sa.StudentId == studentId &&
                      sa.Student != null &&
                      sa.Student.TeacherId == teacherId,
                cancellationToken);

        if (slot is null)
        {
            return Fail("Silinmek istenen müsaitlik aralığı bulunamadı veya hesabınıza ait değil.");
        }

        var info = $"{TeacherAvailabilityService.GetTurkishDayName(slot.DayOfWeek)} ({slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm})";
        _dbContext.StudentAvailabilities.Remove(slot);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{info} müsaitlik aralığı kaldırıldı.");
    }

    public async Task<AvailabilityOperationResult> ClearDaySlotsAsync(
        string teacherId,
        int studentId,
        DayOfWeek dayOfWeek,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var studentExists = await _dbContext.Students
            .AsNoTracking()
            .AnyAsync(s => s.Id == studentId && s.TeacherId == teacherId, cancellationToken);

        if (!studentExists)
        {
            return Fail("Öğrenci bulunamadı veya hesabınıza ait değil.");
        }

        var daySlots = await _dbContext.StudentAvailabilities
            .Where(sa => sa.StudentId == studentId && sa.DayOfWeek == dayOfWeek)
            .ToListAsync(cancellationToken);

        if (daySlots.Count == 0)
        {
            return Ok($"{TeacherAvailabilityService.GetTurkishDayName(dayOfWeek)} günü için zaten müsaitlik kaydı yok.");
        }

        _dbContext.StudentAvailabilities.RemoveRange(daySlots);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{TeacherAvailabilityService.GetTurkishDayName(dayOfWeek)} günündeki {daySlots.Count} müsaitlik aralığı temizlendi.");
    }

    public async Task<AvailabilityOperationResult> AddExceptionAsync(
        string teacherId,
        AddStudentAvailabilityExceptionInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var student = await _dbContext.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == model.StudentId && s.TeacherId == teacherId, cancellationToken);

        if (student is null)
        {
            return Fail("Öğrenci bulunamadı veya hesabınıza ait değil.");
        }

        var hasStart = model.StartLocalTime.HasValue;
        var hasEnd = model.EndLocalTime.HasValue;

        if (hasStart != hasEnd)
        {
            return Fail("Saat aralığı belirtiyorsanız hem başlangıç hem bitiş saatini birlikte giriniz.");
        }

        if (model.IsAvailable && !hasStart)
        {
            return Fail("Ek müsaitlik istisnası için başlangıç ve bitiş saati zorunludur.");
        }

        if (hasStart && hasEnd)
        {
            var timeValidation = ValidateTimeRange(model.StartLocalTime!.Value, model.EndLocalTime!.Value);
            if (timeValidation is not null)
            {
                return Fail(timeValidation);
            }
        }

        var trimmedReason = string.IsNullOrWhiteSpace(model.Reason) ? null : model.Reason.Trim();
        if (trimmedReason is not null && trimmedReason.Length > 300)
        {
            return Fail("İstisna açıklaması en fazla 300 karakter olabilir.");
        }

        var sameDayExceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae => ae.TeacherId == teacherId && ae.StudentId == model.StudentId && ae.Date == model.Date)
            .ToListAsync(cancellationToken);

        var isNewFullDay = !hasStart && !hasEnd;
        if (isNewFullDay && sameDayExceptions.Count > 0)
        {
            return Fail($"{model.Date:dd.MM.yyyy} tarihinde öğrenci için zaten geçici müsaitlik kaydı bulunuyor.");
        }

        if (sameDayExceptions.Any(e => !e.StartLocalTime.HasValue && !e.EndLocalTime.HasValue))
        {
            return Fail($"{model.Date:dd.MM.yyyy} tarihi öğrenci için zaten tüm gün müsait değil olarak işaretli.");
        }

        if (hasStart && hasEnd)
        {
            var overlap = sameDayExceptions.FirstOrDefault(e =>
                e.StartLocalTime.HasValue &&
                e.EndLocalTime.HasValue &&
                e.StartLocalTime.Value < model.EndLocalTime!.Value &&
                model.StartLocalTime!.Value < e.EndLocalTime.Value);

            if (overlap is not null)
            {
                return Fail(
                    $"{model.Date:dd.MM.yyyy} tarihinde girilen geçici aralık, mevcut " +
                    $"{overlap.StartLocalTime!.Value:HH\\:mm}–{overlap.EndLocalTime!.Value:HH\\:mm} kaydı ile çakışıyor.");
            }
        }

        _dbContext.AvailabilityExceptions.Add(new AvailabilityException
        {
            TeacherId = teacherId,
            StudentId = model.StudentId,
            Date = model.Date,
            IsAvailable = model.IsAvailable,
            StartLocalTime = model.StartLocalTime,
            EndLocalTime = model.EndLocalTime,
            Reason = trimmedReason
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        var label = model.IsAvailable
            ? $"ek müsait saat ({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm})"
            : (isNewFullDay ? "tüm gün müsait değil" : $"kısmi müsait değil ({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm})");

        return Ok($"{student.FullName} için {model.Date:dd.MM.yyyy} tarihli {label} kaydı eklendi.");
    }

    public async Task<AvailabilityOperationResult> DeleteExceptionAsync(
        string teacherId,
        int studentId,
        int exceptionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var exception = await _dbContext.AvailabilityExceptions
            .FirstOrDefaultAsync(
                ae => ae.Id == exceptionId && ae.TeacherId == teacherId && ae.StudentId == studentId,
                cancellationToken);

        if (exception is null)
        {
            return Fail("Silinmek istenen geçici müsaitlik kaydı bulunamadı veya hesabınıza ait değil.");
        }

        var dateText = exception.Date.ToString("dd.MM.yyyy");
        _dbContext.AvailabilityExceptions.Remove(exception);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{dateText} tarihli geçici müsaitlik kaydı silindi.");
    }

    public async Task<IReadOnlyList<EffectiveTimeWindow>> GetEffectiveWeeklyWindowsAsync(
        string teacherId,
        int studentId,
        DateOnly weekStartDate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Öğrenci müsaitliklerini okumak için öğretmen oturumu gereklidir.");
        }

        var ownsStudent = await _dbContext.Students
            .AsNoTracking()
            .AnyAsync(s => s.Id == studentId && s.TeacherId == teacherId, cancellationToken);

        if (!ownsStudent)
        {
            return Array.Empty<EffectiveTimeWindow>();
        }

        var weekEndDate = weekStartDate.AddDays(6);

        var regularSlots = await _dbContext.StudentAvailabilities
            .AsNoTracking()
            .Where(sa => sa.StudentId == studentId)
            .OrderBy(sa => sa.StartLocalTime)
            .ToListAsync(cancellationToken);

        var weekExceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae =>
                ae.TeacherId == teacherId &&
                ae.StudentId == studentId &&
                ae.Date >= weekStartDate &&
                ae.Date <= weekEndDate)
            .ToListAsync(cancellationToken);

        var result = new List<EffectiveTimeWindow>();

        for (var offset = 0; offset < 7; offset++)
        {
            var date = weekStartDate.AddDays(offset);
            var dayExceptions = weekExceptions.Where(e => e.Date == date).ToList();

            // Tüm gün müsait değil istisnası varsa o gün tamamen kapalıdır
            if (dayExceptions.Any(e => !e.IsAvailable && !e.StartLocalTime.HasValue && !e.EndLocalTime.HasValue))
            {
                continue;
            }

            var intervals = regularSlots
                .Where(s => s.DayOfWeek == date.DayOfWeek)
                .Select(s => (Start: s.StartLocalTime, End: s.EndLocalTime))
                .ToList();

            // Kısmi kapalı istisnaları çıkar
            foreach (var block in dayExceptions.Where(e => !e.IsAvailable && e.StartLocalTime.HasValue && e.EndLocalTime.HasValue))
            {
                intervals = SubtractInterval(intervals, block.StartLocalTime!.Value, block.EndLocalTime!.Value);
            }

            // Ek müsait saat istisnalarını ekle
            foreach (var extra in dayExceptions.Where(e => e.IsAvailable && e.StartLocalTime.HasValue && e.EndLocalTime.HasValue))
            {
                intervals.Add((extra.StartLocalTime!.Value, extra.EndLocalTime!.Value));
            }

            // Çakışan veya bitişik aralıkları temiz biçimde birleştir
            var merged = MergeIntervals(intervals);
            foreach (var (start, end) in merged)
            {
                result.Add(new EffectiveTimeWindow(date, start, end));
            }
        }

        return result;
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

    private static string? ValidateTimeRange(TimeOnly start, TimeOnly end)
    {
        if (end <= start)
        {
            return "Bitiş saati başlangıç saatinden sonra olmalıdır.";
        }

        var durationMinutes = (end.ToTimeSpan() - start.ToTimeSpan()).TotalMinutes;
        if (durationMinutes < MinSlotDurationMinutes)
        {
            return $"Müsaitlik aralığı en az {MinSlotDurationMinutes} dakika olmalıdır.";
        }

        return null;
    }

    private static AvailabilityOperationResult Ok(string message) =>
        new(true, message, Array.Empty<string>());

    private static AvailabilityOperationResult Fail(string error) =>
        new(false, null, new[] { error });
}

using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Services;

/// <summary>
/// Öğretmenin düzenli çalışma saatlerini, mola/günlük ders yükü ayarlarını ve tarihe özel istisnalarını
/// çakışma ve geçerlilik kurallarıyla yöneten servis (FR-008, FR-048..FR-052, Faz 32).
/// </summary>
public class TeacherAvailabilityService : ITeacherAvailabilityService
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

    public TeacherAvailabilityService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<TeacherAvailabilityPageViewModel> GetAvailabilityPageAsync(
        string teacherId,
        CancellationToken cancellationToken = default)
    {
        EnsureTeacherId(teacherId);

        var slots = await _dbContext.TeacherAvailabilities
            .AsNoTracking()
            .Where(ta => ta.TeacherId == teacherId)
            .OrderBy(ta => ta.StartLocalTime)
            .ThenBy(ta => ta.Id)
            .ToListAsync(cancellationToken);

        var settings = await _dbContext.TeacherSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(ts => ts.TeacherId == teacherId, cancellationToken);

        var exceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae => ae.TeacherId == teacherId && ae.StudentId == null)
            .OrderByDescending(ae => ae.Date)
            .ThenBy(ae => ae.StartLocalTime)
            .ThenBy(ae => ae.Id)
            .ToListAsync(cancellationToken);

        var slotsByDay = slots
            .GroupBy(s => s.DayOfWeek)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<TeacherAvailabilitySlotItemViewModel>)g
                    .Select(s => new TeacherAvailabilitySlotItemViewModel
                    {
                        Id = s.Id,
                        DayOfWeek = s.DayOfWeek,
                        StartLocalTime = s.StartLocalTime,
                        EndLocalTime = s.EndLocalTime
                    })
                    .ToList());

        var days = TurkishWeekOrder
            .Select(day => new TeacherDayAvailabilityGroupViewModel
            {
                DayOfWeek = day,
                DayName = GetTurkishDayName(day),
                Slots = slotsByDay.TryGetValue(day, out var daySlots)
                    ? daySlots
                    : Array.Empty<TeacherAvailabilitySlotItemViewModel>()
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

        return new TeacherAvailabilityPageViewModel
        {
            Days = days,
            Exceptions = exceptionItems,
            Settings = new UpdateTeacherSettingsInputViewModel
            {
                DefaultDurationMinutes = settings?.DefaultDurationMinutes ?? 60,
                MinimumBreakMinutes = settings?.MinimumBreakMinutes ?? 15,
                MaxDailyTeachingMinutes = settings?.MaxDailyTeachingMinutes ?? 360,
                NotificationsEnabled = settings?.NotificationsEnabled ?? true
            }
        };
    }

    public async Task<AvailabilityOperationResult> AddWeeklySlotAsync(
        string teacherId,
        AddTeacherAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        if (!Enum.IsDefined(model.DayOfWeek))
        {
            return Fail("Geçersiz gün seçimi.");
        }

        if (model.EndLocalTime <= model.StartLocalTime)
        {
            return Fail("Bitiş saati başlangıç saatinden sonra olmalıdır.");
        }

        var durationMinutes = (model.EndLocalTime.ToTimeSpan() - model.StartLocalTime.ToTimeSpan()).TotalMinutes;
        if (durationMinutes < MinSlotDurationMinutes)
        {
            return Fail($"Çalışma aralığı en az {MinSlotDurationMinutes} dakika olmalıdır.");
        }

        var existingSlots = await _dbContext.TeacherAvailabilities
            .AsNoTracking()
            .Where(ta => ta.TeacherId == teacherId && ta.DayOfWeek == model.DayOfWeek)
            .ToListAsync(cancellationToken);

        var overlapping = existingSlots.FirstOrDefault(s =>
            s.StartLocalTime < model.EndLocalTime &&
            model.StartLocalTime < s.EndLocalTime);

        if (overlapping is not null)
        {
            return Fail(
                $"{GetTurkishDayName(model.DayOfWeek)} günü için girilen aralık " +
                $"({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm}), mevcut " +
                $"{overlapping.StartLocalTime:HH\\:mm}–{overlapping.EndLocalTime:HH\\:mm} aralığı ile çakışıyor.");
        }

        _dbContext.TeacherAvailabilities.Add(new TeacherAvailability
        {
            TeacherId = teacherId,
            DayOfWeek = model.DayOfWeek,
            StartLocalTime = model.StartLocalTime,
            EndLocalTime = model.EndLocalTime
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok(
            $"{GetTurkishDayName(model.DayOfWeek)} günü için {model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm} çalışma aralığı eklendi.");
    }

    public async Task<AvailabilityOperationResult> DeleteWeeklySlotAsync(
        string teacherId,
        int slotId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var slot = await _dbContext.TeacherAvailabilities
            .FirstOrDefaultAsync(ta => ta.Id == slotId && ta.TeacherId == teacherId, cancellationToken);

        if (slot is null)
        {
            return Fail("Silinmek istenen çalışma aralığı bulunamadı veya hesabınıza ait değil.");
        }

        var info = $"{GetTurkishDayName(slot.DayOfWeek)} ({slot.StartLocalTime:HH\\:mm}–{slot.EndLocalTime:HH\\:mm})";
        _dbContext.TeacherAvailabilities.Remove(slot);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{info} çalışma aralığı kaldırıldı.");
    }

    public async Task<AvailabilityOperationResult> ClearDaySlotsAsync(
        string teacherId,
        DayOfWeek dayOfWeek,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        if (!Enum.IsDefined(dayOfWeek))
        {
            return Fail("Geçersiz gün seçimi.");
        }

        var daySlots = await _dbContext.TeacherAvailabilities
            .Where(ta => ta.TeacherId == teacherId && ta.DayOfWeek == dayOfWeek)
            .ToListAsync(cancellationToken);

        if (daySlots.Count == 0)
        {
            return Ok($"{GetTurkishDayName(dayOfWeek)} günü zaten çalışılmayan gün olarak işaretli.");
        }

        _dbContext.TeacherAvailabilities.RemoveRange(daySlots);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{GetTurkishDayName(dayOfWeek)} günü çalışılmayan gün olarak güncellendi ({daySlots.Count} aralık kaldırıldı).");
    }

    public async Task<AvailabilityOperationResult> UpdateSettingsAsync(
        string teacherId,
        UpdateTeacherSettingsInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        if (model.DefaultDurationMinutes < 15 || model.DefaultDurationMinutes > 240)
        {
            return Fail("Varsayılan ders süresi 15 ile 240 dakika arasında olmalıdır.");
        }

        if (model.MinimumBreakMinutes < 0 || model.MinimumBreakMinutes > 120)
        {
            return Fail("Dersler arası minimum mola süresi 0 ile 120 dakika arasında olmalıdır.");
        }

        if (model.MaxDailyTeachingMinutes < 30 || model.MaxDailyTeachingMinutes > 720)
        {
            return Fail("Günlük maksimum ders süresi 30 ile 720 dakika arasında olmalıdır.");
        }

        if (model.MaxDailyTeachingMinutes < model.DefaultDurationMinutes)
        {
            return Fail("Günlük maksimum ders süresi, varsayılan tek ders süresinden kısa olamaz.");
        }

        var setting = await _dbContext.TeacherSettings
            .FirstOrDefaultAsync(ts => ts.TeacherId == teacherId, cancellationToken);

        if (setting is null)
        {
            setting = new TeacherSetting
            {
                TeacherId = teacherId
            };
            _dbContext.TeacherSettings.Add(setting);
        }

        setting.DefaultDurationMinutes = model.DefaultDurationMinutes;
        setting.MinimumBreakMinutes = model.MinimumBreakMinutes;
        setting.MaxDailyTeachingMinutes = model.MaxDailyTeachingMinutes;
        setting.NotificationsEnabled = model.NotificationsEnabled;

        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok("Çalışma, mola ve günlük maksimum ders süresi ayarlarınız kaydedildi.");
    }

    public async Task<AvailabilityOperationResult> AddExceptionAsync(
        string teacherId,
        AddTeacherAvailabilityExceptionInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var hasStart = model.StartLocalTime.HasValue;
        var hasEnd = model.EndLocalTime.HasValue;

        if (hasStart != hasEnd)
        {
            return Fail("Saat aralığı belirtiyorsanız hem başlangıç hem bitiş saatini birlikte giriniz.");
        }

        if (model.IsAvailable && !hasStart)
        {
            return Fail("Özel çalışma saati istisnası için başlangıç ve bitiş saati zorunludur.");
        }

        if (hasStart && hasEnd)
        {
            if (model.EndLocalTime!.Value <= model.StartLocalTime!.Value)
            {
                return Fail("İstisna bitiş saati başlangıç saatinden sonra olmalıdır.");
            }

            var durationMinutes = (model.EndLocalTime.Value.ToTimeSpan() - model.StartLocalTime.Value.ToTimeSpan()).TotalMinutes;
            if (durationMinutes < MinSlotDurationMinutes)
            {
                return Fail($"İstisna saat aralığı en az {MinSlotDurationMinutes} dakika olmalıdır.");
            }
        }

        var trimmedReason = string.IsNullOrWhiteSpace(model.Reason) ? null : model.Reason.Trim();
        if (trimmedReason is not null && trimmedReason.Length > 300)
        {
            return Fail("İstisna açıklaması en fazla 300 karakter olabilir.");
        }

        var sameDayExceptions = await _dbContext.AvailabilityExceptions
            .AsNoTracking()
            .Where(ae => ae.TeacherId == teacherId && ae.StudentId == null && ae.Date == model.Date)
            .ToListAsync(cancellationToken);

        var isNewFullDay = !hasStart && !hasEnd;
        if (isNewFullDay && sameDayExceptions.Count > 0)
        {
            return Fail($"{model.Date:dd.MM.yyyy} tarihinde zaten istisna kaydı bulunuyor. Tüm gün izin eklemek için önce o günkü mevcut kayıtları kaldırınız.");
        }

        if (sameDayExceptions.Any(e => !e.StartLocalTime.HasValue && !e.EndLocalTime.HasValue))
        {
            return Fail($"{model.Date:dd.MM.yyyy} tarihi zaten tüm gün izinli olarak işaretli.");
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
                    $"{model.Date:dd.MM.yyyy} tarihinde girilen istisna aralığı, mevcut " +
                    $"{overlap.StartLocalTime!.Value:HH\\:mm}–{overlap.EndLocalTime!.Value:HH\\:mm} istisnası ile çakışıyor.");
            }
        }

        _dbContext.AvailabilityExceptions.Add(new AvailabilityException
        {
            TeacherId = teacherId,
            StudentId = null,
            Date = model.Date,
            IsAvailable = model.IsAvailable,
            StartLocalTime = model.StartLocalTime,
            EndLocalTime = model.EndLocalTime,
            Reason = trimmedReason
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        var label = model.IsAvailable
            ? $"özel çalışma saati ({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm})"
            : (isNewFullDay ? "tüm gün izin" : $"kısmi kapalı saat ({model.StartLocalTime:HH\\:mm}–{model.EndLocalTime:HH\\:mm})");

        return Ok($"{model.Date:dd.MM.yyyy} tarihi için {label} istisnası kaydedildi.");
    }

    public async Task<AvailabilityOperationResult> DeleteExceptionAsync(
        string teacherId,
        int exceptionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var exception = await _dbContext.AvailabilityExceptions
            .FirstOrDefaultAsync(
                ae => ae.Id == exceptionId && ae.TeacherId == teacherId && ae.StudentId == null,
                cancellationToken);

        if (exception is null)
        {
            return Fail("Silinmek istenen istisna kaydı bulunamadı veya hesabınıza ait değil.");
        }

        var dateText = exception.Date.ToString("dd.MM.yyyy");
        _dbContext.AvailabilityExceptions.Remove(exception);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok($"{dateText} tarihli istisna kaydı silindi.");
    }

    public static string GetTurkishDayName(DayOfWeek day) =>
        day switch
        {
            DayOfWeek.Monday => "Pazartesi",
            DayOfWeek.Tuesday => "Salı",
            DayOfWeek.Wednesday => "Çarşamba",
            DayOfWeek.Thursday => "Perşembe",
            DayOfWeek.Friday => "Cuma",
            DayOfWeek.Saturday => "Cumartesi",
            DayOfWeek.Sunday => "Pazar",
            _ => day.ToString()
        };

    private static void EnsureTeacherId(string teacherId)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Müsaitlik bilgilerini görüntülemek için öğretmen oturumu gereklidir.");
        }
    }

    private static AvailabilityOperationResult Ok(string message) =>
        new(true, message, Array.Empty<string>());

    private static AvailabilityOperationResult Fail(string error) =>
        new(false, null, new[] { error });
}

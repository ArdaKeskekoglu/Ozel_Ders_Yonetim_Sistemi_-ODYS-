using System.Collections.Concurrent;
using System.Data;
using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.Web.Services;

/// <summary>
/// Öğretmenin ders ücret tahakkukları (LessonCharges) için tam, kısmi ve çoklu ders toplu tahsilat (Payment)
/// ve tahakkuk dağıtımı (PaymentAllocation) oluşturmasını, aşırı tahsilat korumasını (BR-07) ve öğretmen sahiplik
/// izolasyonunu (FR-008, FR-071..FR-075, BR-06..BR-08, BR-14, DEC-03) yürüten servis.
/// </summary>
public class PaymentService : IPaymentService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TeacherPaymentLocks =
        new(StringComparer.Ordinal);

    private readonly ApplicationDbContext _dbContext;
    private readonly TimeZoneInfo _timeZone;

    public PaymentService(
        ApplicationDbContext dbContext,
        TimeZoneInfo? timeZone = null)
    {
        _dbContext = dbContext;
        _timeZone = timeZone ?? ResolveTurkeyTimeZone();
    }

    public async Task<PaymentOperationResult> RecordFullLessonPaymentAsync(
        string teacherId,
        RecordFullLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        return await RecordLessonPaymentInternalAsync(
            teacherId,
            model.LessonId,
            model.Amount,
            model.Method,
            model.Note,
            cancellationToken);
    }

    public async Task<PaymentOperationResult> RecordLessonPaymentAsync(
        string teacherId,
        RecordLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (model.Amount <= 0m)
        {
            return Fail("Tahsilat tutarı 0'dan büyük olmalıdır.");
        }

        return await RecordLessonPaymentInternalAsync(
            teacherId,
            model.LessonId,
            model.Amount,
            model.Method,
            model.Note,
            cancellationToken);
    }

    public async Task<StudentBatchPaymentViewModel?> PrepareStudentBatchPaymentViewModelAsync(
        string teacherId,
        int studentId,
        StudentBatchPaymentViewModel? existingModel = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Toplu tahsilat ekranını görüntülemek için öğretmen oturumu gereklidir.");
        }

        var student = await _dbContext.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(
                s => s.Id == studentId && s.TeacherId == teacherId,
                cancellationToken);

        if (student is null)
        {
            return null;
        }

        var rawActiveCharges = await _dbContext.LessonCharges
            .AsNoTracking()
            .Include(lc => lc.PaymentAllocations)
            .ThenInclude(pa => pa.Payment)
            .Include(lc => lc.Lesson)
            .ThenInclude(l => l!.StudentSubject)
            .ThenInclude(ss => ss!.Subject)
            .Where(lc =>
                lc.State == LessonChargeState.Active &&
                lc.Amount > 0m &&
                lc.Lesson != null &&
                lc.Lesson.StudentSubject != null &&
                lc.Lesson.StudentSubject.StudentId == studentId &&
                lc.Lesson.StudentSubject.Student != null &&
                lc.Lesson.StudentSubject.Student.TeacherId == teacherId)
            .OrderBy(lc => lc.Lesson!.StartUtc)
            .ThenBy(lc => lc.Id)
            .ToListAsync(cancellationToken);

        var openItems = new List<OpenLessonChargeItemViewModel>();
        foreach (var lc in rawActiveCharges)
        {
            var paidAmount = lc.PaymentAllocations
                .Where(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                .Sum(pa => pa.Amount);

            var remaining = decimal.Round(lc.Amount - paidAmount, 2);
            if (remaining <= 0m)
            {
                continue;
            }

            var startUtc = DateTime.SpecifyKind(lc.Lesson!.StartUtc, DateTimeKind.Utc);
            var endUtc = DateTime.SpecifyKind(lc.Lesson.EndUtc, DateTimeKind.Utc);
            var startLocal = TimeZoneInfo.ConvertTimeFromUtc(startUtc, _timeZone);
            var endLocal = TimeZoneInfo.ConvertTimeFromUtc(endUtc, _timeZone);
            var lessonDate = DateOnly.FromDateTime(startLocal);

            openItems.Add(new OpenLessonChargeItemViewModel
            {
                LessonChargeId = lc.Id,
                LessonId = lc.LessonId,
                StudentSubjectId = lc.Lesson.StudentSubjectId,
                SubjectName = lc.Lesson.StudentSubject!.Subject?.Name ?? "Ders",
                LessonDate = lessonDate,
                DayNameTr = GetTurkishDayName(lessonDate.DayOfWeek),
                StartUtc = startUtc,
                StartLocal = startLocal,
                EndLocal = endLocal,
                DurationMinutes = lc.Lesson.DurationMinutes,
                ChargeAmount = lc.Amount,
                PaidAmount = paidAmount
            });
        }

        if (existingModel is not null)
        {
            existingModel.StudentId = student.Id;
            existingModel.StudentFullName = student.FullName;
            existingModel.OpenCharges = openItems;
            return existingModel;
        }

        var defaultAllocations = openItems
            .Select(item => new PaymentAllocationInputItemViewModel
            {
                LessonChargeId = item.LessonChargeId,
                IsSelected = true,
                AllocatedAmount = item.RemainingBalance
            })
            .ToList();

        return new StudentBatchPaymentViewModel
        {
            StudentId = student.Id,
            StudentFullName = student.FullName,
            PaymentAmount = openItems.Sum(i => i.RemainingBalance),
            AutoDistributeOldestFirst = true,
            Method = PaymentMethod.Cash,
            Allocations = defaultAllocations,
            OpenCharges = openItems
        };
    }

    public async Task<PaymentOperationResult> RecordStudentBatchPaymentAsync(
        string teacherId,
        StudentBatchPaymentViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var totalPaymentAmount = decimal.Round(model.PaymentAmount, 2);
        if (totalPaymentAmount <= 0m)
        {
            return Fail("Tahsilat tutarı 0'dan büyük olmalıdır.");
        }

        if (!string.IsNullOrWhiteSpace(model.Note) && model.Note.Trim().Length > 500)
        {
            return Fail("Tahsilat notu en fazla 500 karakter olabilir.");
        }

        return await ExecuteTeacherAtomicPaymentWriteAsync(
            teacherId,
            async ct =>
            {
                var student = await _dbContext.Students
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        s => s.Id == model.StudentId && s.TeacherId == teacherId,
                        ct);

                if (student is null)
                {
                    return Fail("Tahsilat kaydedilmek istenen öğrenci bulunamadı veya hesabınıza ait değil.");
                }

                var activeCharges = await _dbContext.LessonCharges
                    .Include(lc => lc.PaymentAllocations)
                    .ThenInclude(pa => pa.Payment)
                    .Include(lc => lc.Lesson)
                    .ThenInclude(l => l!.StudentSubject)
                    .ThenInclude(ss => ss!.Subject)
                    .Where(lc =>
                        lc.State == LessonChargeState.Active &&
                        lc.Amount > 0m &&
                        lc.Lesson != null &&
                        lc.Lesson.StudentSubject != null &&
                        lc.Lesson.StudentSubject.StudentId == model.StudentId &&
                        lc.Lesson.StudentSubject.Student != null &&
                        lc.Lesson.StudentSubject.Student.TeacherId == teacherId)
                    .OrderBy(lc => lc.Lesson!.StartUtc)
                    .ThenBy(lc => lc.Id)
                    .ToListAsync(ct);

                var openChargeBalances = new List<(LessonCharge Charge, decimal RemainingBalance)>();
                foreach (var charge in activeCharges)
                {
                    var alreadyPaid = charge.PaymentAllocations
                        .Where(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                        .Sum(pa => pa.Amount);

                    var remaining = decimal.Round(charge.Amount - alreadyPaid, 2);
                    if (remaining > 0m)
                    {
                        openChargeBalances.Add((charge, remaining));
                    }
                }

                if (openChargeBalances.Count == 0)
                {
                    return Fail($"'{student.FullName}' adlı öğrencinin ödenmemiş açık ders tahakkuku bulunmuyor.");
                }

                var plannedAllocations = new List<(LessonCharge Charge, decimal Amount)>();

                if (model.AutoDistributeOldestFirst)
                {
                    // Öğretmen belirli dersleri seçmişse yalnızca seçili olanlara, hiç liste gelmemişse tüm açık derslere en eskiden başlayarak dağıt (DEC-03)
                    var selectedIds = model.Allocations?
                        .Where(a => a.IsSelected)
                        .Select(a => a.LessonChargeId)
                        .ToHashSet();

                    var candidateCharges = (selectedIds is not null && selectedIds.Count > 0)
                        ? openChargeBalances.Where(c => selectedIds.Contains(c.Charge.Id)).ToList()
                        : openChargeBalances;

                    if (candidateCharges.Count == 0)
                    {
                        return Fail("Tahsilatın dağıtılacağı en az bir açık ders tahakkuku seçmelisiniz.");
                    }

                    var maxAllocatable = candidateCharges.Sum(c => c.RemainingBalance);
                    if (totalPaymentAmount > maxAllocatable)
                    {
                        return Fail($"Girilen tahsilat tutarı ({totalPaymentAmount:N2} ₺), seçilen derslerin toplam kalan açık borcunu ({maxAllocatable:N2} ₺) aşamaz (BR-07).");
                    }

                    var remainingToDistribute = totalPaymentAmount;
                    foreach (var (charge, remainingBalance) in candidateCharges)
                    {
                        if (remainingToDistribute <= 0m)
                        {
                            break;
                        }

                        var allocated = Math.Min(remainingBalance, remainingToDistribute);
                        plannedAllocations.Add((charge, allocated));
                        remainingToDistribute = decimal.Round(remainingToDistribute - allocated, 2);
                    }
                }
                else
                {
                    // Manuel ders bazlı dağıtım: Her bir satırın kalan borcunu aşmadığı ve toplamlarının PaymentAmount'a eşit olduğu doğrulanır (BR-07)
                    var openLookup = openChargeBalances.ToDictionary(c => c.Charge.Id, c => c);
                    var manualItems = model.Allocations?
                        .Where(a => a.IsSelected && a.AllocatedAmount.GetValueOrDefault() > 0m)
                        .ToList() ?? new List<PaymentAllocationInputItemViewModel>();

                    if (manualItems.Count == 0)
                    {
                        return Fail("Manuel dağıtımda en az bir ders tahakkuku için 0'dan büyük bir dağıtım tutarı belirlemelisiniz.");
                    }

                    foreach (var item in manualItems)
                    {
                        var amount = decimal.Round(item.AllocatedAmount!.Value, 2);
                        if (amount <= 0m)
                        {
                            return Fail("Dağıtım tutarları 0'dan büyük olmalıdır.");
                        }

                        if (!openLookup.TryGetValue(item.LessonChargeId, out var target))
                        {
                            return Fail("Seçilen ders tahakkuklarından biri bulunamadı, hesabınıza ait değil veya borcu zaten kapanmış.");
                        }

                        if (amount > target.RemainingBalance)
                        {
                            return Fail($"Tahakkuk #{target.Charge.Id} için girilen dağıtım tutarı ({amount:N2} ₺), o dersin kalan açık borcunu ({target.RemainingBalance:N2} ₺) aşamaz (BR-07).");
                        }

                        plannedAllocations.Add((target.Charge, amount));
                    }

                    var allocatedSum = decimal.Round(plannedAllocations.Sum(a => a.Amount), 2);
                    if (allocatedSum != totalPaymentAmount)
                    {
                        return Fail($"Derslere dağıtılan tutarların toplamı ({allocatedSum:N2} ₺), toplam tahsilat tutarına ({totalPaymentAmount:N2} ₺) eşit olmalıdır (BR-07).");
                    }
                }

                var utcNow = DateTime.UtcNow;
                var payment = new Payment
                {
                    TeacherId = teacherId,
                    StudentId = student.Id,
                    Amount = totalPaymentAmount,
                    ReceivedAtUtc = utcNow,
                    Method = model.Method,
                    Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim()
                };

                foreach (var (charge, allocatedAmount) in plannedAllocations)
                {
                    payment.Allocations.Add(new PaymentAllocation
                    {
                        Payment = payment,
                        LessonChargeId = charge.Id,
                        Amount = allocatedAmount
                    });
                }

                _dbContext.Payments.Add(payment);
                await _dbContext.SaveChangesAsync(ct);

                var fullyClosedCount = plannedAllocations.Count(a =>
                {
                    var openItem = openChargeBalances.First(c => c.Charge.Id == a.Charge.Id);
                    return a.Amount >= openItem.RemainingBalance;
                });
                var partialCount = plannedAllocations.Count - fullyClosedCount;

                var summaryDetail = partialCount > 0
                    ? $"({fullyClosedCount} ders tam, {partialCount} ders kısmi olarak ödendi)"
                    : $"({fullyClosedCount} ders tamamen kapatıldı)";

                return new PaymentOperationResult(
                    true,
                    payment,
                    $"{student.FullName} için {totalPaymentAmount:N2} ₺ tutarında tahsilat kaydedildi ve {plannedAllocations.Count} ders tahakkukuna dağıtıldı {summaryDetail}.",
                    Array.Empty<string>());
            },
            cancellationToken);
    }

    public async Task<TeacherReceivablesSummaryViewModel> GetTeacherReceivablesSummaryAsync(
        string teacherId,
        string? searchTerm = null,
        bool onlyWithOpenBalance = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Alacak ve bakiye özetini görüntülemek için öğretmen oturumu gereklidir.");
        }

        var normalizedSearch = string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim();

        var students = await _dbContext.Students
            .AsNoTracking()
            .Where(s => s.TeacherId == teacherId)
            .OrderBy(s => s.IsArchived)
            .ThenBy(s => s.FirstName)
            .ThenBy(s => s.LastName)
            .ToListAsync(cancellationToken);

        var activeCharges = await _dbContext.LessonCharges
            .AsNoTracking()
            .Include(lc => lc.PaymentAllocations)
            .ThenInclude(pa => pa.Payment)
            .Include(lc => lc.Lesson)
            .ThenInclude(l => l!.StudentSubject)
            .Where(lc =>
                lc.State == LessonChargeState.Active &&
                lc.Amount > 0m &&
                lc.Lesson != null &&
                lc.Lesson.StudentSubject != null &&
                lc.Lesson.StudentSubject.Student != null &&
                lc.Lesson.StudentSubject.Student.TeacherId == teacherId)
            .ToListAsync(cancellationToken);

        var activePayments = await _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.TeacherId == teacherId && !p.VoidedAtUtc.HasValue)
            .ToListAsync(cancellationToken);

        var chargesByStudent = activeCharges
            .GroupBy(lc => lc.Lesson!.StudentSubject!.StudentId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var lastPaymentByStudent = activePayments
            .GroupBy(p => p.StudentId)
            .ToDictionary(g => g.Key, g => (DateTime?)g.Max(p => p.ReceivedAtUtc));

        var allBalanceItems = new List<StudentBalanceSummaryItemViewModel>(students.Count);
        decimal globalTotalAccrued = 0m;
        decimal globalTotalCollected = 0m;
        int globalOpenChargeCount = 0;

        foreach (var student in students)
        {
            decimal studentAccrued = 0m;
            decimal studentPaid = 0m;
            int accruedLessonCount = 0;
            int openChargeLessonCount = 0;

            if (chargesByStudent.TryGetValue(student.Id, out var studentCharges))
            {
                accruedLessonCount = studentCharges.Count;
                foreach (var charge in studentCharges)
                {
                    var chargePaid = charge.PaymentAllocations
                        .Where(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                        .Sum(pa => pa.Amount);

                    var remaining = decimal.Round(charge.Amount - chargePaid, 2);
                    if (remaining > 0m)
                    {
                        openChargeLessonCount++;
                    }

                    studentAccrued += charge.Amount;
                    studentPaid += Math.Min(charge.Amount, chargePaid);
                }
            }

            studentAccrued = decimal.Round(studentAccrued, 2);
            studentPaid = decimal.Round(studentPaid, 2);

            globalTotalAccrued += studentAccrued;
            globalTotalCollected += studentPaid;
            globalOpenChargeCount += openChargeLessonCount;

            lastPaymentByStudent.TryGetValue(student.Id, out var lastPaymentAt);

            allBalanceItems.Add(new StudentBalanceSummaryItemViewModel
            {
                StudentId = student.Id,
                StudentFullName = student.FullName,
                PhoneNumber = student.PhoneNumber,
                IsArchived = student.IsArchived,
                AccruedLessonCount = accruedLessonCount,
                OpenChargeLessonCount = openChargeLessonCount,
                TotalAccruedAmount = studentAccrued,
                TotalPaidAmount = studentPaid,
                LastPaymentAtUtc = lastPaymentAt
            });
        }

        var studentsWithOpenBalanceCount = allBalanceItems.Count(b => b.HasOpenBalance);

        IEnumerable<StudentBalanceSummaryItemViewModel> filtered = allBalanceItems;

        if (onlyWithOpenBalance)
        {
            filtered = filtered.Where(b => b.HasOpenBalance);
        }

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            filtered = filtered.Where(b =>
                b.StudentFullName.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(b.PhoneNumber) && b.PhoneNumber.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase)));
        }

        var orderedItems = filtered
            .OrderByDescending(b => b.RemainingBalance)
            .ThenBy(b => b.StudentFullName)
            .ToList();

        return new TeacherReceivablesSummaryViewModel
        {
            SearchTerm = normalizedSearch,
            OnlyWithOpenBalance = onlyWithOpenBalance,
            TotalAccruedAmount = decimal.Round(globalTotalAccrued, 2),
            TotalCollectedAmount = decimal.Round(globalTotalCollected, 2),
            TotalStudentsWithOpenBalanceCount = studentsWithOpenBalanceCount,
            TotalOpenLessonChargesCount = globalOpenChargeCount,
            StudentBalances = orderedItems
        };
    }

    private async Task<PaymentOperationResult> RecordLessonPaymentInternalAsync(
        string teacherId,
        int lessonId,
        decimal? requestedAmount,
        PaymentMethod method,
        string? note,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        if (!string.IsNullOrWhiteSpace(note) && note.Trim().Length > 500)
        {
            return Fail("Tahsilat notu en fazla 500 karakter olabilir.");
        }

        return await ExecuteTeacherAtomicPaymentWriteAsync(
            teacherId,
            async ct =>
            {
                var lesson = await _dbContext.Lessons
                    .Include(l => l.Charge)
                    .ThenInclude(c => c!.PaymentAllocations)
                    .ThenInclude(pa => pa.Payment)
                    .Include(l => l.StudentSubject)
                    .ThenInclude(ss => ss!.Student)
                    .Include(l => l.StudentSubject)
                    .ThenInclude(ss => ss!.Subject)
                    .FirstOrDefaultAsync(
                        l => l.Id == lessonId &&
                             l.StudentSubject != null &&
                             l.StudentSubject.Student != null &&
                             l.StudentSubject.Student.TeacherId == teacherId &&
                             l.StudentSubject.Subject != null &&
                             l.StudentSubject.Subject.TeacherId == teacherId,
                        ct);

                if (lesson is null || lesson.StudentSubject?.Student is null || lesson.StudentSubject.Subject is null)
                {
                    return Fail("Ödeme kaydedilmek istenen ders oturumu bulunamadı veya bu ders üzerinde yetkiniz yok.");
                }

                if (lesson.Charge is null || lesson.Charge.State != LessonChargeState.Active || lesson.Charge.Amount <= 0m)
                {
                    return Fail("Bu ders oturumu için aktif bir ücret tahakkuku bulunmuyor. Önce yoklama veya ücret kararını tamamlayınız.");
                }

                var charge = lesson.Charge;
                var alreadyPaidAmount = charge.PaymentAllocations
                    .Where(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                    .Sum(pa => pa.Amount);

                var remainingBalance = decimal.Round(charge.Amount - alreadyPaidAmount, 2);
                if (remainingBalance <= 0m)
                {
                    return Fail("Bu ders oturumunun ücreti zaten tamamen tahsil edilmiş durumda (Kalan borç: 0,00 ₺).");
                }

                var amountToPay = requestedAmount.HasValue
                    ? decimal.Round(requestedAmount.Value, 2)
                    : remainingBalance;

                if (amountToPay <= 0m)
                {
                    return Fail("Tahsilat tutarı 0'dan büyük olmalıdır.");
                }

                if (amountToPay > remainingBalance)
                {
                    return Fail($"Girilen tahsilat tutarı ({amountToPay:N2} ₺), bu dersin kalan açık borcunu ({remainingBalance:N2} ₺) aşamaz (BR-07).");
                }

                var utcNow = DateTime.UtcNow;
                var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

                var payment = new Payment
                {
                    TeacherId = teacherId,
                    StudentId = lesson.StudentSubject.StudentId,
                    Amount = amountToPay,
                    ReceivedAtUtc = utcNow,
                    Method = method,
                    Note = trimmedNote
                };

                var allocation = new PaymentAllocation
                {
                    Payment = payment,
                    LessonChargeId = charge.Id,
                    Amount = amountToPay
                };

                payment.Allocations.Add(allocation);
                _dbContext.Payments.Add(payment);
                await _dbContext.SaveChangesAsync(ct);

                var newRemaining = decimal.Round(remainingBalance - amountToPay, 2);
                var studentName = lesson.StudentSubject.Student.FullName;
                var subjectName = lesson.StudentSubject.Subject.Name;

                var infoMessage = newRemaining == 0m
                    ? $"{studentName} — '{subjectName}' dersi için {amountToPay:N2} ₺ tutarında ödeme kaydedildi. Bu dersin kalan borcu 0,00 ₺ oldu."
                    : $"{studentName} — '{subjectName}' dersi için {amountToPay:N2} ₺ tutarında kısmi ödeme kaydedildi. Bu dersin kalan borcu: {newRemaining:N2} ₺.";

                return new PaymentOperationResult(
                    true,
                    payment,
                    infoMessage,
                    Array.Empty<string>());
            },
            cancellationToken);
    }

    private async Task<PaymentOperationResult> ExecuteTeacherAtomicPaymentWriteAsync(
        string teacherId,
        Func<CancellationToken, Task<PaymentOperationResult>> action,
        CancellationToken cancellationToken)
    {
        var teacherLock = TeacherPaymentLocks.GetOrAdd(teacherId, static _ => new SemaphoreSlim(1, 1));
        await teacherLock.WaitAsync(cancellationToken);

        try
        {
            var isRelational = _dbContext.Database.IsRelational();
            await using var transaction = isRelational
                ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : null;

            try
            {
                var result = await action(cancellationToken);
                if (transaction is not null)
                {
                    if (result.Succeeded)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }
                    else
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }
                }

                return result;
            }
            catch (DbUpdateException)
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return Fail("Ödeme kaydı sırasında veritabanı işlem hatası oluştu. Lütfen tekrar deneyiniz.");
            }
        }
        finally
        {
            teacherLock.Release();
        }
    }

    private static PaymentOperationResult Fail(string error) =>
        new(false, null, null, new[] { error });

    private static string GetTurkishDayName(DayOfWeek dayOfWeek) =>
        dayOfWeek switch
        {
            DayOfWeek.Monday => "Pazartesi",
            DayOfWeek.Tuesday => "Salı",
            DayOfWeek.Wednesday => "Çarşamba",
            DayOfWeek.Thursday => "Perşembe",
            DayOfWeek.Friday => "Cuma",
            DayOfWeek.Saturday => "Cumartesi",
            DayOfWeek.Sunday => "Pazar",
            _ => string.Empty
        };

    private static TimeZoneInfo ResolveTurkeyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
        catch
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
            }
            catch
            {
                return TimeZoneInfo.CreateCustomTimeZone(
                    "TRT",
                    TimeSpan.FromHours(3),
                    "Türkiye Saati (UTC+3)",
                    "Türkiye Standart Saati");
            }
        }
    }
}

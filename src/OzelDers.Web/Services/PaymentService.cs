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

    private static readonly ConcurrentDictionary<string, DateTime> ProcessedClientRequestIds =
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
                string? requestKey = null;
                if (!string.IsNullOrWhiteSpace(model.ClientRequestId))
                {
                    requestKey = $"{teacherId}:{model.ClientRequestId.Trim()}";
                    if (ProcessedClientRequestIds.ContainsKey(requestKey))
                    {
                        return Fail("Bu tahsilat işlemi zaten kaydedildi. Çift tahsilat oluşmaması için istek tekrarlanmadı.");
                    }
                }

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

                if (requestKey is not null)
                {
                    ProcessedClientRequestIds[requestKey] = utcNow;
                }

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

    public async Task<PaymentHistoryViewModel> GetPaymentHistoryAsync(
        string teacherId,
        int? studentId = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        PaymentMethod? method = null,
        bool includeVoided = true,
        int page = 1,
        int pageSize = 15,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Ödeme geçmişini görüntülemek için öğretmen oturumu gereklidir.");
        }

        var normalizedPageSize = Math.Clamp(pageSize, 5, 100);
        var requestedPage = Math.Max(1, page);

        var availableStudents = await _dbContext.Students
            .AsNoTracking()
            .Where(s => s.TeacherId == teacherId)
            .OrderBy(s => s.IsArchived)
            .ThenBy(s => s.FirstName)
            .ThenBy(s => s.LastName)
            .Select(s => new PaymentStudentFilterOptionViewModel
            {
                StudentId = s.Id,
                FullName = s.FirstName + " " + s.LastName,
                IsArchived = s.IsArchived
            })
            .ToListAsync(cancellationToken);

        // 1. Üst bölümdeki 3 genel finansal kart ve tarihsel bakiye hesabı için öğretmenin tüm geçerli tahakkuk ve ödemelerini al
        var allActiveCharges = await _dbContext.LessonCharges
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

        decimal globalTotalAccrued = 0m;
        decimal globalTotalCollected = 0m;
        foreach (var lc in allActiveCharges)
        {
            var paidOnCharge = lc.PaymentAllocations
                .Where(pa => pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                .Sum(pa => pa.Amount);

            globalTotalAccrued += lc.Amount;
            globalTotalCollected += Math.Min(lc.Amount, paidOnCharge);
        }

        globalTotalAccrued = decimal.Round(globalTotalAccrued, 2);
        globalTotalCollected = decimal.Round(globalTotalCollected, 2);

        // 2. Filtrelenmiş ödeme geçmişi sorgusu (kararlı sıralama: ReceivedAtUtc DESC, Id DESC)
        var query = _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.Student)
            .Include(p => p.Allocations)
            .ThenInclude(a => a.LessonCharge)
            .ThenInclude(lc => lc!.Lesson)
            .ThenInclude(l => l!.StudentSubject)
            .ThenInclude(ss => ss!.Subject)
            .Where(p => p.TeacherId == teacherId);

        if (studentId.HasValue && studentId.Value > 0)
        {
            var targetStudentId = studentId.Value;
            query = query.Where(p => p.StudentId == targetStudentId);
        }

        if (startDate.HasValue)
        {
            var startLocal = startDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(startLocal, _timeZone);
            query = query.Where(p => p.ReceivedAtUtc >= startUtc);
        }

        if (endDate.HasValue)
        {
            var endExclusiveLocal = endDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var endExclusiveUtc = TimeZoneInfo.ConvertTimeToUtc(endExclusiveLocal, _timeZone);
            query = query.Where(p => p.ReceivedAtUtc < endExclusiveUtc);
        }

        if (method.HasValue)
        {
            var targetMethod = method.Value;
            query = query.Where(p => p.Method == targetMethod);
        }

        if (!includeVoided)
        {
            query = query.Where(p => !p.VoidedAtUtc.HasValue);
        }

        var filteredAllPayments = await query
            .OrderByDescending(p => p.ReceivedAtUtc)
            .ThenByDescending(p => p.Id)
            .ToListAsync(cancellationToken);

        var totalMatchingCount = filteredAllPayments.Count;
        var filteredActiveCount = filteredAllPayments.Count(p => !p.VoidedAtUtc.HasValue);
        var filteredActiveTotalAmount = decimal.Round(
            filteredAllPayments.Where(p => !p.VoidedAtUtc.HasValue).Sum(p => p.Amount),
            2);
        var filteredVoidedCount = totalMatchingCount - filteredActiveCount;

        var totalPages = totalMatchingCount == 0
            ? 1
            : (int)Math.Ceiling(totalMatchingCount / (double)normalizedPageSize);
        var currentPage = Math.Min(requestedPage, totalPages);

        var pagedRawPayments = filteredAllPayments
            .Skip((currentPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .ToList();

        // 3. Yalnızca mevcut sayfada yer alan öğrencilerin tarihsel "Ödeme Öncesi Borç" ve "Ödeme Sonrası Kalan" değerlerini hesapla
        var pageStudentIds = pagedRawPayments
            .Select(p => p.StudentId)
            .Distinct()
            .ToHashSet();

        var historicalBalanceLookup = await ComputeHistoricalPaymentBalancesAsync(
            teacherId,
            pageStudentIds,
            allActiveCharges,
            cancellationToken);

        var paymentItems = pagedRawPayments
            .Select(p =>
            {
                decimal? before = null;
                decimal? after = null;
                if (!p.VoidedAtUtc.HasValue && historicalBalanceLookup.TryGetValue(p.Id, out var bal))
                {
                    before = bal.Before;
                    after = bal.After;
                }

                return MapToPaymentHistoryItem(p, before, after);
            })
            .ToList();

        var recentAuditLogs = await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(a => a.TeacherId == teacherId && a.EntityType == "Payment")
            .OrderByDescending(a => a.OccurredAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(25)
            .Select(a => new PaymentAuditLogItemViewModel
            {
                Id = a.Id,
                EntityId = a.EntityId,
                Action = a.Action,
                OccurredAtUtc = a.OccurredAtUtc,
                ChangeSummary = a.ChangeSummary
            })
            .ToListAsync(cancellationToken);

        return new PaymentHistoryViewModel
        {
            StudentId = studentId,
            StartDate = startDate,
            EndDate = endDate,
            Method = method,
            IncludeVoided = includeVoided,
            TotalAccruedAmount = globalTotalAccrued,
            TotalCollectedAmount = globalTotalCollected,
            FilteredActiveTotalAmount = filteredActiveTotalAmount,
            FilteredActiveCount = filteredActiveCount,
            FilteredVoidedCount = filteredVoidedCount,
            CurrentPage = currentPage,
            PageSize = normalizedPageSize,
            TotalMatchingCount = totalMatchingCount,
            AvailableStudents = availableStudents,
            Payments = paymentItems,
            RecentAuditLogs = recentAuditLogs
        };
    }

    /// <summary>
    /// Verilen öğrenciler için her aktif ödemenin (ReceivedAtUtc, Id) kronolojik sırasına göre
    /// "Ödeme Öncesi Borç" ve "Ödeme Sonrası Kalan" bakiyelerini deterministik olarak hesaplar.
    /// İlgili ödeme anına kadar tahakkuk etmiş (veya o/önceki ödemelerce dağıtım görmüş) geçerli tahakkuklar ile
    /// önceki aktif ödemeler dikkate alınır.
    /// </summary>
    private async Task<Dictionary<int, (decimal Before, decimal After)>> ComputeHistoricalPaymentBalancesAsync(
        string teacherId,
        HashSet<int> studentIds,
        IReadOnlyList<LessonCharge> allTeacherActiveCharges,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, (decimal Before, decimal After)>();
        if (studentIds.Count == 0)
        {
            return result;
        }

        var studentActivePayments = await _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.Allocations)
            .Where(p =>
                p.TeacherId == teacherId &&
                !p.VoidedAtUtc.HasValue &&
                studentIds.Contains(p.StudentId))
            .OrderBy(p => p.ReceivedAtUtc)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

        var chargesByStudent = allTeacherActiveCharges
            .Where(lc => studentIds.Contains(lc.Lesson!.StudentSubject!.StudentId))
            .GroupBy(lc => lc.Lesson!.StudentSubject!.StudentId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var paymentsByStudent = studentActivePayments
            .GroupBy(p => p.StudentId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var studentId in studentIds)
        {
            if (!paymentsByStudent.TryGetValue(studentId, out var orderedPayments))
            {
                continue;
            }

            chargesByStudent.TryGetValue(studentId, out var studentCharges);
            studentCharges ??= new List<LessonCharge>();

            decimal cumulativePaidBefore = 0m;
            var referencedChargeIdsSoFar = new HashSet<int>();

            foreach (var payment in orderedPayments)
            {
                foreach (var alloc in payment.Allocations)
                {
                    referencedChargeIdsSoFar.Add(alloc.LessonChargeId);
                }

                // Bu ödeme anına kadar tahakkuk etmiş veya bu/önceki ödemelerce dağıtılmış tüm geçerli tahakkuklar
                var accruedUpToPayment = decimal.Round(
                    studentCharges
                        .Where(lc =>
                            lc.AccruedAtUtc <= payment.ReceivedAtUtc ||
                            referencedChargeIdsSoFar.Contains(lc.Id))
                        .Sum(lc => lc.Amount),
                    2);

                var balanceBefore = Math.Max(0m, decimal.Round(accruedUpToPayment - cumulativePaidBefore, 2));
                var balanceAfter = Math.Max(0m, decimal.Round(balanceBefore - payment.Amount, 2));

                result[payment.Id] = (balanceBefore, balanceAfter);
                cumulativePaidBefore = decimal.Round(cumulativePaidBefore + payment.Amount, 2);
            }
        }

        return result;
    }

    public async Task<PaymentDetailsViewModel?> GetPaymentDetailsAsync(
        string teacherId,
        int paymentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Ödeme detayını görüntülemek için öğretmen oturumu gereklidir.");
        }

        var payment = await _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.Student)
            .Include(p => p.Allocations)
            .ThenInclude(a => a.LessonCharge)
            .ThenInclude(lc => lc!.PaymentAllocations)
            .ThenInclude(pa => pa.Payment)
            .Include(p => p.Allocations)
            .ThenInclude(a => a.LessonCharge)
            .ThenInclude(lc => lc!.Lesson)
            .ThenInclude(l => l!.StudentSubject)
            .ThenInclude(ss => ss!.Subject)
            .FirstOrDefaultAsync(
                p => p.Id == paymentId && p.TeacherId == teacherId,
                cancellationToken);

        if (payment is null)
        {
            return null;
        }

        decimal maxCorrectable = 0m;
        foreach (var alloc in payment.Allocations)
        {
            if (alloc.LessonCharge is null || alloc.LessonCharge.State != LessonChargeState.Active)
            {
                continue;
            }

            var otherActivePaid = alloc.LessonCharge.PaymentAllocations
                .Where(pa => pa.PaymentId != payment.Id && pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                .Sum(pa => pa.Amount);

            var capacity = Math.Max(0m, decimal.Round(alloc.LessonCharge.Amount - otherActivePaid, 2));
            maxCorrectable += capacity;
        }

        var auditLogs = await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(a => a.TeacherId == teacherId && a.EntityType == "Payment" && a.EntityId == paymentId)
            .OrderByDescending(a => a.OccurredAtUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => new PaymentAuditLogItemViewModel
            {
                Id = a.Id,
                EntityId = a.EntityId,
                Action = a.Action,
                OccurredAtUtc = a.OccurredAtUtc,
                ChangeSummary = a.ChangeSummary
            })
            .ToListAsync(cancellationToken);

        return new PaymentDetailsViewModel
        {
            Payment = MapToPaymentHistoryItem(payment),
            MaxCorrectableAmount = decimal.Round(maxCorrectable, 2),
            AuditLogs = auditLogs
        };
    }

    public async Task<PaymentCorrectionPreviewViewModel?> GetPaymentCorrectionPreviewAsync(
        string teacherId,
        int paymentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Ödeme düzeltme önizlemesi için öğretmen oturumu gereklidir.");
        }

        var payment = await _dbContext.Payments
            .AsNoTracking()
            .Include(p => p.Student)
            .Include(p => p.Allocations)
            .FirstOrDefaultAsync(
                p => p.Id == paymentId && p.TeacherId == teacherId && !p.VoidedAtUtc.HasValue,
                cancellationToken);

        if (payment is null)
        {
            return null;
        }

        var studentActiveCharges = await _dbContext.LessonCharges
            .AsNoTracking()
            .Include(lc => lc.PaymentAllocations)
            .ThenInclude(pa => pa.Payment)
            .Include(lc => lc.Lesson)
            .Where(lc =>
                lc.State == LessonChargeState.Active &&
                lc.Amount > 0m &&
                lc.Lesson != null &&
                lc.Lesson.StudentSubject != null &&
                lc.Lesson.StudentSubject.StudentId == payment.StudentId &&
                lc.Lesson.StudentSubject.Student != null &&
                lc.Lesson.StudentSubject.Student.TeacherId == teacherId)
            .ToListAsync(cancellationToken);

        var studentActivePayments = await _dbContext.Payments
            .AsNoTracking()
            .Where(p =>
                p.TeacherId == teacherId &&
                p.StudentId == payment.StudentId &&
                !p.VoidedAtUtc.HasValue)
            .ToListAsync(cancellationToken);

        var studentTotalAccrued = decimal.Round(studentActiveCharges.Sum(lc => lc.Amount), 2);
        var otherActivePaymentsTotal = decimal.Round(
            studentActivePayments.Where(p => p.Id != payment.Id).Sum(p => p.Amount),
            2);
        var currentTotalPaid = decimal.Round(otherActivePaymentsTotal + payment.Amount, 2);
        var currentRemainingDebt = Math.Max(0m, decimal.Round(studentTotalAccrued - currentTotalPaid, 2));

        // Bu ödeme tarihine kadar tahakkuk etmiş (veya bu ödemenin zaten bağlı olduğu) aktif tahakkuklarda
        // diğer ödemelerin dağıtımlarını değiştirmeden kullanılabilecek toplam güvenli kapasite
        var originalChargeIds = payment.Allocations
            .Select(a => a.LessonChargeId)
            .ToHashSet();

        decimal safeAllocationCapacity = 0m;
        foreach (var charge in studentActiveCharges)
        {
            if (!originalChargeIds.Contains(charge.Id) && charge.AccruedAtUtc > payment.ReceivedAtUtc)
            {
                continue;
            }

            var otherActivePaidOnCharge = charge.PaymentAllocations
                .Where(pa => pa.PaymentId != payment.Id && pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                .Sum(pa => pa.Amount);

            var capacity = Math.Max(0m, decimal.Round(charge.Amount - otherActivePaidOnCharge, 2));
            safeAllocationCapacity += capacity;
        }

        var globalMaxByAccrual = Math.Max(0m, decimal.Round(studentTotalAccrued - otherActivePaymentsTotal, 2));
        var maxSafeCorrectable = decimal.Round(Math.Min(globalMaxByAccrual, safeAllocationCapacity), 2);

        var subsequentActiveCount = studentActivePayments.Count(p =>
            p.Id != payment.Id &&
            (p.ReceivedAtUtc > payment.ReceivedAtUtc ||
             (p.ReceivedAtUtc == payment.ReceivedAtUtc && p.Id > payment.Id)));

        var receivedUtc = DateTime.SpecifyKind(payment.ReceivedAtUtc, DateTimeKind.Utc);
        var receivedLocal = TimeZoneInfo.ConvertTimeFromUtc(receivedUtc, _timeZone);

        return new PaymentCorrectionPreviewViewModel
        {
            PaymentId = payment.Id,
            StudentId = payment.StudentId,
            StudentFullName = payment.Student?.FullName ?? $"Öğrenci #{payment.StudentId}",
            CurrentAmount = payment.Amount,
            CurrentMethod = payment.Method,
            CurrentNote = payment.Note,
            ReceivedAtLocal = receivedLocal,
            StudentTotalAccrued = studentTotalAccrued,
            StudentOtherActivePaymentsTotal = otherActivePaymentsTotal,
            StudentCurrentRemainingDebt = currentRemainingDebt,
            MaxSafeCorrectableAmount = maxSafeCorrectable,
            SubsequentActivePaymentsCount = subsequentActiveCount
        };
    }

    public async Task<PaymentOperationResult> VoidPaymentAsync(
        string teacherId,
        VoidPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var trimmedReason = model.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < 3 || trimmedReason.Length > 500)
        {
            return Fail("Ödeme iptal gerekçesi en az 3, en fazla 500 karakter olmalıdır.");
        }

        return await ExecuteTeacherAtomicPaymentWriteAsync(
            teacherId,
            async ct =>
            {
                var payment = await _dbContext.Payments
                    .Include(p => p.Student)
                    .Include(p => p.Allocations)
                    .FirstOrDefaultAsync(
                        p => p.Id == model.PaymentId && p.TeacherId == teacherId,
                        ct);

                if (payment is null)
                {
                    return Fail("İptal edilmek istenen tahsilat kaydı bulunamadı veya hesabınıza ait değil.");
                }

                if (payment.VoidedAtUtc.HasValue)
                {
                    return Fail("Bu tahsilat kaydı zaten iptal edilmiş durumda.");
                }

                var utcNow = DateTime.UtcNow;
                payment.VoidedAtUtc = utcNow;
                payment.VoidReason = trimmedReason;

                var studentName = payment.Student?.FullName ?? $"Öğrenci #{payment.StudentId}";
                var summary = $"Tahsilat #{payment.Id} ({payment.Amount:N2} ₺, {GetPaymentMethodText(payment.Method)}, {payment.Allocations.Count} ders dağıtımı) iptal edildi. Gerekçe: {trimmedReason}";

                _dbContext.AuditLogs.Add(new AuditLog
                {
                    TeacherId = teacherId,
                    ActorId = teacherId,
                    EntityType = "Payment",
                    EntityId = payment.Id,
                    Action = "PaymentVoided",
                    OccurredAtUtc = utcNow,
                    ChangeSummary = TruncateText(summary, 1000)
                });

                await _dbContext.SaveChangesAsync(ct);

                return new PaymentOperationResult(
                    true,
                    payment,
                    $"{studentName} için #{payment.Id} numaralı ({payment.Amount:N2} ₺) tahsilat iptal edildi; ilgili ders borçları geri açıldı ve denetim izi kaydedildi.",
                    Array.Empty<string>());
            },
            cancellationToken);
    }

    public async Task<PaymentOperationResult> CorrectPaymentAsync(
        string teacherId,
        CorrectPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var trimmedReason = model.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < 3 || trimmedReason.Length > 500)
        {
            return Fail("Düzeltme gerekçesi en az 3, en fazla 500 karakter olmalıdır.");
        }

        var newAmount = decimal.Round(model.NewAmount, 2);
        if (newAmount <= 0m)
        {
            return Fail("Düzeltilmiş tahsilat tutarı 0'dan büyük olmalıdır.");
        }

        var normalizedNewNote = string.IsNullOrWhiteSpace(model.NewNote) ? null : model.NewNote.Trim();
        if (normalizedNewNote is not null && normalizedNewNote.Length > 500)
        {
            return Fail("Tahsilat notu en fazla 500 karakter olabilir.");
        }

        return await ExecuteTeacherAtomicPaymentWriteAsync(
            teacherId,
            async ct =>
            {
                var payment = await _dbContext.Payments
                    .Include(p => p.Student)
                    .Include(p => p.Allocations)
                    .ThenInclude(a => a.LessonCharge)
                    .ThenInclude(lc => lc!.PaymentAllocations)
                    .ThenInclude(pa => pa.Payment)
                    .Include(p => p.Allocations)
                    .ThenInclude(a => a.LessonCharge)
                    .ThenInclude(lc => lc!.Lesson)
                    .FirstOrDefaultAsync(
                        p => p.Id == model.PaymentId && p.TeacherId == teacherId,
                        ct);

                if (payment is null)
                {
                    return Fail("Düzeltilmek istenen tahsilat kaydı bulunamadı veya hesabınıza ait değil.");
                }

                if (payment.VoidedAtUtc.HasValue)
                {
                    return Fail("İptal edilmiş bir tahsilat kaydı üzerinde düzeltme yapılamaz.");
                }

                var utcNow = DateTime.UtcNow;
                var studentName = payment.Student?.FullName ?? $"Öğrenci #{payment.StudentId}";

                // Durum 1: Tutar değişmedi, yalnızca ödeme yöntemi veya not güncelleniyor
                if (newAmount == payment.Amount)
                {
                    if (model.NewMethod == payment.Method && string.Equals(normalizedNewNote, payment.Note, StringComparison.Ordinal))
                    {
                        return Fail("Ödeme kaydında herhangi bir değişiklik yapılmadı.");
                    }

                    var oldMethodText = GetPaymentMethodText(payment.Method);
                    var newMethodText = GetPaymentMethodText(model.NewMethod);
                    var oldNoteText = string.IsNullOrWhiteSpace(payment.Note) ? "—" : payment.Note;
                    var newNoteText = string.IsNullOrWhiteSpace(normalizedNewNote) ? "—" : normalizedNewNote;

                    payment.Method = model.NewMethod;
                    payment.Note = normalizedNewNote;

                    var metadataSummary =
                        $"Tahsilat #{payment.Id} ({payment.Amount:N2} ₺) bilgileri güncellendi. Yöntem: {oldMethodText} → {newMethodText}, Not: '{oldNoteText}' → '{newNoteText}'. Gerekçe: {trimmedReason}";

                    _dbContext.AuditLogs.Add(new AuditLog
                    {
                        TeacherId = teacherId,
                        ActorId = teacherId,
                        EntityType = "Payment",
                        EntityId = payment.Id,
                        Action = "PaymentMetadataUpdated",
                        OccurredAtUtc = utcNow,
                        ChangeSummary = TruncateText(metadataSummary, 1000)
                    });

                    await _dbContext.SaveChangesAsync(ct);

                    return new PaymentOperationResult(
                        true,
                        payment,
                        $"{studentName} için #{payment.Id} numaralı tahsilat bilgileri güncellendi ve denetim izi kaydedildi.",
                        Array.Empty<string>());
                }

                // Durum 2: Tutar değişti -> Öğrenci toplam tahakkuk ve güvenli dağıtım kontrolleri yapılır (C3, BR-07)
                var studentActiveCharges = await _dbContext.LessonCharges
                    .Include(lc => lc.PaymentAllocations)
                    .ThenInclude(pa => pa.Payment)
                    .Include(lc => lc.Lesson)
                    .Where(lc =>
                        lc.State == LessonChargeState.Active &&
                        lc.Amount > 0m &&
                        lc.Lesson != null &&
                        lc.Lesson.StudentSubject != null &&
                        lc.Lesson.StudentSubject.StudentId == payment.StudentId &&
                        lc.Lesson.StudentSubject.Student != null &&
                        lc.Lesson.StudentSubject.Student.TeacherId == teacherId)
                    .OrderBy(lc => lc.Lesson!.StartUtc)
                    .ThenBy(lc => lc.Id)
                    .ToListAsync(ct);

                var otherActivePaymentsTotal = await _dbContext.Payments
                    .Where(p =>
                        p.TeacherId == teacherId &&
                        p.StudentId == payment.StudentId &&
                        !p.VoidedAtUtc.HasValue &&
                        p.Id != payment.Id)
                    .SumAsync(p => p.Amount, ct);

                var studentTotalActiveAccrued = decimal.Round(studentActiveCharges.Sum(lc => lc.Amount), 2);
                var projectedTotalActivePayments = decimal.Round(otherActivePaymentsTotal + newAmount, 2);

                if (projectedTotalActivePayments > studentTotalActiveAccrued)
                {
                    var excess = decimal.Round(projectedTotalActivePayments - studentTotalActiveAccrued, 2);
                    return Fail(
                        $"Düzeltme reddedildi: Öğrencinin toplam geçerli ders tahakkuku {studentTotalActiveAccrued:N2} ₺ iken " +
                        $"düzeltilmiş toplam aktif ödeme {projectedTotalActivePayments:N2} ₺ oluyor ({excess:N2} ₺ fazla tahsilat).");
                }

                // Yalnızca bu ödemenin mevcut dağıtıldığı tahakkuklar veya bu ödeme tarihine kadar tahakkuk etmiş
                // aktif dersler kullanılabilir (gelecek tarihteki derslere veya diğer ödemelerin dağıtımlarına sessizce dokunulmaz)
                var originalChargeIds = payment.Allocations
                    .Select(a => a.LessonChargeId)
                    .ToHashSet();

                var eligibleCharges = studentActiveCharges
                    .Where(lc => originalChargeIds.Contains(lc.Id) || lc.AccruedAtUtc <= payment.ReceivedAtUtc)
                    .OrderByDescending(lc => originalChargeIds.Contains(lc.Id))
                    .ThenBy(lc => lc.Lesson?.StartUtc ?? DateTime.MinValue)
                    .ThenBy(lc => lc.Id)
                    .ToList();

                var chargeCapacities = new List<(LessonCharge Charge, decimal AvailableCapacity)>();
                foreach (var charge in eligibleCharges)
                {
                    var otherActivePaid = charge.PaymentAllocations
                        .Where(pa => pa.PaymentId != payment.Id && pa.Payment is not null && !pa.Payment.VoidedAtUtc.HasValue)
                        .Sum(pa => pa.Amount);

                    var capacity = Math.Max(0m, decimal.Round(charge.Amount - otherActivePaid, 2));
                    if (capacity > 0m)
                    {
                        chargeCapacities.Add((charge, capacity));
                    }
                }

                var maxSafeCapacity = decimal.Round(chargeCapacities.Sum(c => c.AvailableCapacity), 2);
                if (newAmount > maxSafeCapacity)
                {
                    return Fail(
                        $"Düzeltme reddedildi: Bu ödeme tarihine kadar tahakkuk etmiş derslerde diğer ödemelerin dağıtımları değiştirilmeden " +
                        $"dağıtılabilecek en yüksek güvenli tutar {maxSafeCapacity:N2} ₺'dir ({newAmount:N2} ₺ tutarı sonraki/diğer ödemelerin dağıtımlarıyla çakışıyor).");
                }

                payment.VoidedAtUtc = utcNow;
                payment.VoidReason = TruncateText($"Düzeltme nedeniyle iptal ({payment.Amount:N2} ₺ → {newAmount:N2} ₺): {trimmedReason}", 500);

                var replacementPayment = new Payment
                {
                    TeacherId = teacherId,
                    StudentId = payment.StudentId,
                    Amount = newAmount,
                    ReceivedAtUtc = payment.ReceivedAtUtc,
                    Method = model.NewMethod,
                    Note = normalizedNewNote ?? $"Tahsilat #{payment.Id} düzeltmesi: {trimmedReason}"
                };

                var remainingToAllocate = newAmount;
                foreach (var (charge, capacity) in chargeCapacities)
                {
                    if (remainingToAllocate <= 0m)
                    {
                        break;
                    }

                    var allocated = Math.Min(capacity, remainingToAllocate);
                    replacementPayment.Allocations.Add(new PaymentAllocation
                    {
                        Payment = replacementPayment,
                        LessonChargeId = charge.Id,
                        Amount = allocated
                    });
                    remainingToAllocate = decimal.Round(remainingToAllocate - allocated, 2);
                }

                _dbContext.Payments.Add(replacementPayment);
                await _dbContext.SaveChangesAsync(ct);

                var oldCorrectionSummary =
                    $"Tahsilat #{payment.Id} ({payment.Amount:N2} ₺, {GetPaymentMethodText(payment.Method)}) düzeltme ile iptal edilip yeni Tahsilat #{replacementPayment.Id} ({newAmount:N2} ₺, {GetPaymentMethodText(model.NewMethod)}) oluşturuldu. Gerekçe: {trimmedReason}";

                var newCorrectionSummary =
                    $"Tahsilat #{payment.Id} ({payment.Amount:N2} ₺) kaydının düzeltmesi olarak #{replacementPayment.Id} ({newAmount:N2} ₺, {GetPaymentMethodText(model.NewMethod)}, {replacementPayment.Allocations.Count} ders dağıtımı) oluşturuldu. Gerekçe: {trimmedReason}";

                _dbContext.AuditLogs.AddRange(
                    new AuditLog
                    {
                        TeacherId = teacherId,
                        ActorId = teacherId,
                        EntityType = "Payment",
                        EntityId = payment.Id,
                        Action = "PaymentCorrected",
                        OccurredAtUtc = utcNow,
                        ChangeSummary = TruncateText(oldCorrectionSummary, 1000)
                    },
                    new AuditLog
                    {
                        TeacherId = teacherId,
                        ActorId = teacherId,
                        EntityType = "Payment",
                        EntityId = replacementPayment.Id,
                        Action = "PaymentCorrected",
                        OccurredAtUtc = utcNow,
                        ChangeSummary = TruncateText(newCorrectionSummary, 1000)
                    });

                await _dbContext.SaveChangesAsync(ct);

                return new PaymentOperationResult(
                    true,
                    replacementPayment,
                    $"{studentName} için #{payment.Id} numaralı tahsilat ({payment.Amount:N2} ₺ → {newAmount:N2} ₺) kontrollü şekilde düzeltildi; yeni tahsilat #{replacementPayment.Id} olarak kaydedildi ve denetim izi oluşturuldu.",
                    Array.Empty<string>());
            },
            cancellationToken);
    }

    private PaymentHistoryItemViewModel MapToPaymentHistoryItem(
        Payment p,
        decimal? balanceBeforePayment = null,
        decimal? balanceAfterPayment = null)
    {
        var receivedUtc = DateTime.SpecifyKind(p.ReceivedAtUtc, DateTimeKind.Utc);
        var receivedLocal = TimeZoneInfo.ConvertTimeFromUtc(receivedUtc, _timeZone);

        var allocatedLessons = p.Allocations
            .OrderBy(a => a.LessonCharge?.Lesson?.StartUtc ?? DateTime.MinValue)
            .ThenBy(a => a.Id)
            .Select(a =>
            {
                var lesson = a.LessonCharge?.Lesson;
                var startLocal = lesson is not null
                    ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(lesson.StartUtc, DateTimeKind.Utc), _timeZone)
                    : receivedLocal;
                var endLocal = lesson is not null
                    ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(lesson.EndUtc, DateTimeKind.Utc), _timeZone)
                    : receivedLocal;

                return new PaymentAllocatedLessonItemViewModel
                {
                    AllocationId = a.Id,
                    LessonChargeId = a.LessonChargeId,
                    LessonId = lesson?.Id ?? 0,
                    SubjectName = lesson?.StudentSubject?.Subject?.Name ?? "Ders",
                    LessonDate = DateOnly.FromDateTime(startLocal),
                    TimeRangeText = $"{startLocal:HH:mm} – {endLocal:HH:mm}",
                    ChargeAmount = a.LessonCharge?.Amount ?? a.Amount,
                    AllocatedAmount = a.Amount
                };
            })
            .ToList();

        return new PaymentHistoryItemViewModel
        {
            PaymentId = p.Id,
            StudentId = p.StudentId,
            StudentFullName = p.Student?.FullName ?? $"Öğrenci #{p.StudentId}",
            Amount = p.Amount,
            BalanceBeforePayment = balanceBeforePayment,
            BalanceAfterPayment = balanceAfterPayment,
            ReceivedAtUtc = receivedUtc,
            ReceivedAtLocal = receivedLocal,
            Method = p.Method,
            Note = p.Note,
            IsVoided = p.VoidedAtUtc.HasValue,
            VoidedAtUtc = p.VoidedAtUtc,
            VoidReason = p.VoidReason,
            Allocations = allocatedLessons
        };
    }

    private static string GetPaymentMethodText(PaymentMethod method) =>
        method switch
        {
            PaymentMethod.Cash => "Nakit",
            PaymentMethod.BankTransfer => "Havale / EFT",
            PaymentMethod.Card => "Kart",
            _ => "Diğer"
        };

    private static string TruncateText(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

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

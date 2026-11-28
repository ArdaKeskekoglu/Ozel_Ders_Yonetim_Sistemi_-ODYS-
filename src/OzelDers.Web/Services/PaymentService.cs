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
/// Öğretmenin ders ücret tahakkukları (LessonCharges) için tahsilat (Payment) ve tahakkuk dağıtımı (PaymentAllocation)
/// oluşturmasını, aşırı tahsilat korumasını (BR-07) ve öğretmen sahiplik izolasyonunu (FR-008, BR-14) yürüten servis.
/// </summary>
public class PaymentService : IPaymentService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TeacherPaymentLocks =
        new(StringComparer.Ordinal);

    private readonly ApplicationDbContext _dbContext;

    public PaymentService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<PaymentOperationResult> RecordFullLessonPaymentAsync(
        string teacherId,
        RecordFullLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        if (!string.IsNullOrWhiteSpace(model.Note) && model.Note.Trim().Length > 500)
        {
            return Fail("Tahsilat notu en fazla 500 karakter olabilir.");
        }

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
                var lesson = await _dbContext.Lessons
                    .Include(l => l.Charge)
                    .ThenInclude(c => c!.PaymentAllocations)
                    .ThenInclude(pa => pa.Payment)
                    .Include(l => l.StudentSubject)
                    .ThenInclude(ss => ss!.Student)
                    .Include(l => l.StudentSubject)
                    .ThenInclude(ss => ss!.Subject)
                    .FirstOrDefaultAsync(
                        l => l.Id == model.LessonId &&
                             l.StudentSubject != null &&
                             l.StudentSubject.Student != null &&
                             l.StudentSubject.Student.TeacherId == teacherId &&
                             l.StudentSubject.Subject != null &&
                             l.StudentSubject.Subject.TeacherId == teacherId,
                        cancellationToken);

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

                var utcNow = DateTime.UtcNow;
                var trimmedNote = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim();

                var payment = new Payment
                {
                    TeacherId = teacherId,
                    StudentId = lesson.StudentSubject.StudentId,
                    Amount = remainingBalance,
                    ReceivedAtUtc = utcNow,
                    Method = model.Method,
                    Note = trimmedNote
                };

                var allocation = new PaymentAllocation
                {
                    Payment = payment,
                    LessonChargeId = charge.Id,
                    Amount = remainingBalance
                };

                payment.Allocations.Add(allocation);
                _dbContext.Payments.Add(payment);
                await _dbContext.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                var studentName = lesson.StudentSubject.Student.FullName;
                var subjectName = lesson.StudentSubject.Subject.Name;

                return new PaymentOperationResult(
                    true,
                    payment,
                    $"{studentName} — '{subjectName}' dersi için {remainingBalance:N2} ₺ tutarında tam ödeme kaydedildi. Bu dersin kalan borcu 0,00 ₺ oldu.",
                    Array.Empty<string>());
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
}

using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class FullLessonPaymentTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task RecordFullLessonPaymentAsync_CreatesPaymentAndAllocation_ReducesRemainingDebtToZero_AndPreventsDuplicateFullPayment()
    {
        await using var context = CreateDbContext(nameof(RecordFullLessonPaymentAsync_CreatesPaymentAndAllocation_ReducesRemainingDebtToZero_AndPreventsDuplicateFullPayment));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };

        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject
        {
            StudentId = ahmet.Id,
            SubjectId = math.Id,
            HourlyRate = 1000m,
            DefaultDurationMinutes = 90, // 1.5 saat -> 1500 TL
            WeeklyTargetCount = 1,
            IsActive = true
        };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var lesson = Lesson.CreateFromStudentSubject(
            enrollment,
            new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context);

        // 1. Öğretmen yoklamayı "Geldi" olarak tamamlayıp ödemeyi sonra kaydetmek üzere bırakıyor (FR-072, FR-082)
        var attendanceResult = await scheduleService.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended
            });
        Assert.True(attendanceResult.Succeeded);

        // Tahakkuk oluştu ancak ödeme yapılmadı: Kalan borç 1500 TL, PaymentStatus = Unpaid
        var detailsBeforePayment = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.NotNull(detailsBeforePayment);
        Assert.True(detailsBeforePayment.HasActiveCharge);
        Assert.Equal(1500m, detailsBeforePayment.AccruedChargeAmount);
        Assert.Equal(0m, detailsBeforePayment.PaidAmount);
        Assert.Equal(1500m, detailsBeforePayment.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.Unpaid, detailsBeforePayment.PaymentStatus);

        // 2. Öğretmen ders için tam ödeme kaydediyor (FR-071, BR-06)
        var paymentResult = await paymentService.RecordFullLessonPaymentAsync(
            "teacher-1",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Method = PaymentMethod.BankTransfer,
                Note = "FAST ile tam ödeme alındı"
            });

        Assert.True(paymentResult.Succeeded);
        Assert.NotNull(paymentResult.Payment);
        Assert.Equal(1500m, paymentResult.Payment.Amount);
        Assert.Equal(PaymentMethod.BankTransfer, paymentResult.Payment.Method);
        Assert.Single(paymentResult.Payment.Allocations);

        // 3. Ödeme sonrası dersin kalan borcu 0.00 TL ve durumu Paid (Tam Ödendi) olmalı
        var detailsAfterPayment = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.NotNull(detailsAfterPayment);
        Assert.Equal(1500m, detailsAfterPayment.PaidAmount);
        Assert.Equal(0m, detailsAfterPayment.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.Paid, detailsAfterPayment.PaymentStatus);
        Assert.Single(detailsAfterPayment.PaymentAllocations);

        // 4. Aynı derse ikinci kez tam ödeme kaydedilmek istendiğinde aşırı tahsilat engellenmeli (BR-07)
        var duplicatePaymentAttempt = await paymentService.RecordFullLessonPaymentAsync(
            "teacher-1",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Method = PaymentMethod.Cash
            });

        Assert.False(duplicatePaymentAttempt.Succeeded);
        Assert.Equal(1, await context.Payments.CountAsync());
    }

    [Fact]
    public async Task RecordFullLessonPaymentAsync_RejectsUnaccruedLesson_UnauthorizedTeacher_AndProtectsPaidChargeFromBeingWaived()
    {
        await using var context = CreateDbContext(nameof(RecordFullLessonPaymentAsync_RejectsUnaccruedLesson_UnauthorizedTeacher_AndProtectsPaidChargeFromBeingWaived));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Demir" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };

        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject
        {
            StudentId = ahmet.Id,
            SubjectId = math.Id,
            HourlyRate = 1200m,
            DefaultDurationMinutes = 60,
            WeeklyTargetCount = 1,
            IsActive = true
        };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var lesson = Lesson.CreateFromStudentSubject(
            enrollment,
            new DateTime(2026, 11, 11, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context);

        // Henüz tahakkuk oluşmamış (yoklaması alınmamış) derse ödeme kaydedilemez
        var beforeAccrual = await paymentService.RecordFullLessonPaymentAsync(
            "teacher-1",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Method = PaymentMethod.Cash
            });
        Assert.False(beforeAccrual.Succeeded);

        // Öğrenci gelmedi ancak öğretmen devamsızlık ücreti alınmasına (Charge) karar verdi
        await scheduleService.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Absent,
                FeeDecision = LessonFeeDecision.Charge
            });

        // Başka bir öğretmen bu derse ödeme kaydedemez (FR-008, BR-14)
        var wrongTeacher = await paymentService.RecordFullLessonPaymentAsync(
            "teacher-2",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Method = PaymentMethod.Cash
            });
        Assert.False(wrongTeacher.Succeeded);

        // Kendi öğretmeni tam ödemeyi kaydediyor
        var validPayment = await paymentService.RecordFullLessonPaymentAsync(
            "teacher-1",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Method = PaymentMethod.Cash
            });
        Assert.True(validPayment.Succeeded);

        // Ödemesi alınmış bir tahakkuk doğrudan Waive (0 TL) yapılamaz; finansal bütünlük korunur (BR-10)
        var waivePaidAttempt = await scheduleService.SetLessonFeeDecisionAsync(
            "teacher-1",
            new SetLessonFeeDecisionInputViewModel
            {
                LessonId = lesson.Id,
                FeeDecision = LessonFeeDecision.Waive,
                Reason = "Ödeme sonrası sıfırlama denemesi"
            });
        Assert.False(waivePaidAttempt.Succeeded);
    }
}

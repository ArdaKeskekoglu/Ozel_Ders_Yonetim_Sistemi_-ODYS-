using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class PartialAndBatchPaymentTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task RecordLessonPaymentAsync_SupportsMultiplePartialPaymentsUntilFullSettlement_AndRejectsOverpayment()
    {
        await using var context = CreateDbContext(nameof(RecordLessonPaymentAsync_SupportsMultiplePartialPaymentsUntilFullSettlement_AndRejectsOverpayment));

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
            DefaultDurationMinutes = 60, // 1000 TL ders ücreti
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
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        // 1. Kısmi ödeme: 1000 TL dersin 600 TL'si ödeniyor (FR-073, docs/03-is-kurallari.md Örnek Tablo)
        var partial1 = await paymentService.RecordLessonPaymentAsync(
            "teacher-1",
            new RecordLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Amount = 600m,
                Method = PaymentMethod.Cash,
                Note = "İlk kısmi ödeme"
            });

        Assert.True(partial1.Succeeded);

        var detailsAfterPartial = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.NotNull(detailsAfterPartial);
        Assert.Equal(600m, detailsAfterPartial.PaidAmount);
        Assert.Equal(400m, detailsAfterPartial.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.PartiallyPaid, detailsAfterPartial.PaymentStatus);

        // 2. Kalan 400 TL borç varken 500 TL ödenmeye çalışılırsa aşırı tahsilat reddedilmeli (BR-07)
        var overpayAttempt = await paymentService.RecordLessonPaymentAsync(
            "teacher-1",
            new RecordLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Amount = 500m,
                Method = PaymentMethod.Cash
            });
        Assert.False(overpayAttempt.Succeeded);

        // 3. Kalan 400 TL ikinci kısmi ödemeyle tamamlandığında ders Paid (Tam Ödendi) durumuna geçmeli
        var partial2 = await paymentService.RecordLessonPaymentAsync(
            "teacher-1",
            new RecordLessonPaymentInputViewModel
            {
                LessonId = lesson.Id,
                Amount = 400m,
                Method = PaymentMethod.BankTransfer,
                Note = "Kalan bakiye tamamlandı"
            });

        Assert.True(partial2.Succeeded);

        var detailsAfterFull = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.NotNull(detailsAfterFull);
        Assert.Equal(1000m, detailsAfterFull.PaidAmount);
        Assert.Equal(0m, detailsAfterFull.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.Paid, detailsAfterFull.PaymentStatus);
        Assert.Equal(2, detailsAfterFull.PaymentAllocations.Count);
    }

    [Fact]
    public async Task RecordStudentBatchPaymentAsync_AutoDistributesAcrossMultipleLessonsChronologically_WithPartialRemainder()
    {
        await using var context = CreateDbContext(nameof(RecordStudentBatchPaymentAsync_AutoDistributesAcrossMultipleLessonsChronologically_WithPartialRemainder));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Demir" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        var physics = new Subject { TeacherId = "teacher-1", Name = "Fizik", IsDefault = false };

        context.Students.Add(ahmet);
        context.Subjects.AddRange(math, physics);
        await context.SaveChangesAsync();

        var mathEnrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        var physicsEnrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = physics.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.AddRange(mathEnrollment, physicsEnrollment);
        await context.SaveChangesAsync();

        // 3 ayrı ders: 1000 TL (9 Kasım), 1200 TL (11 Kasım), 1000 TL (13 Kasım) -> Toplam 3200 TL tahakkuk
        var l1 = Lesson.CreateFromStudentSubject(mathEnrollment, new DateTime(2026, 11, 9, 14, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(physicsEnrollment, new DateTime(2026, 11, 11, 14, 0, 0, DateTimeKind.Utc));
        var l3 = Lesson.CreateFromStudentSubject(mathEnrollment, new DateTime(2026, 11, 13, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2, l3);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.BatchRecordAttendanceAsync(
            "teacher-1",
            new BatchRecordAttendanceInputViewModel
            {
                LessonIds = new List<int> { l1.Id, l2.Id, l3.Id },
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        // Öğretmen 2500 TL toplu ödeme alıyor (FR-074, BR-06):
        // En eski dersten başlayarak:
        // - 1. ders (9 Kasım - 1000 TL) -> 1000 TL (Tam kapanır)
        // - 2. ders (11 Kasım - 1200 TL) -> 1200 TL (Tam kapanır)
        // - 3. ders (13 Kasım - 1000 TL) -> 300 TL (Kısmi ödenir, 700 TL borç kalır)
        var batchVm = await paymentService.PrepareStudentBatchPaymentViewModelAsync("teacher-1", ahmet.Id);
        Assert.NotNull(batchVm);
        Assert.Equal(3, batchVm.OpenCharges.Count);
        Assert.Equal(3200m, batchVm.TotalRemainingBalance);

        batchVm.PaymentAmount = 2500m;
        batchVm.AutoDistributeOldestFirst = true;
        batchVm.Method = PaymentMethod.BankTransfer;
        batchVm.Note = "Kasım ayı toplu EFT";

        var batchResult = await paymentService.RecordStudentBatchPaymentAsync("teacher-1", batchVm);
        Assert.True(batchResult.Succeeded);
        Assert.NotNull(batchResult.Payment);
        Assert.Equal(2500m, batchResult.Payment.Amount);
        Assert.Equal(3, batchResult.Payment.Allocations.Count);

        var d1 = await scheduleService.GetLessonDetailsAsync("teacher-1", l1.Id);
        var d2 = await scheduleService.GetLessonDetailsAsync("teacher-1", l2.Id);
        var d3 = await scheduleService.GetLessonDetailsAsync("teacher-1", l3.Id);

        Assert.Equal(LessonPaymentStatus.Paid, d1!.PaymentStatus);
        Assert.Equal(0m, d1.RemainingBalance);

        Assert.Equal(LessonPaymentStatus.Paid, d2!.PaymentStatus);
        Assert.Equal(0m, d2.RemainingBalance);

        Assert.Equal(LessonPaymentStatus.PartiallyPaid, d3!.PaymentStatus);
        Assert.Equal(300m, d3.PaidAmount);
        Assert.Equal(700m, d3.RemainingBalance);
    }

    [Fact]
    public async Task RecordStudentBatchPaymentAsync_ManualAllocation_EnforcesSumEqualityAndChargeBalanceBounds()
    {
        await using var context = CreateDbContext(nameof(RecordStudentBatchPaymentAsync_ManualAllocation_EnforcesSumEqualityAndChargeBalanceBounds));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };

        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 10, 10, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.BatchRecordAttendanceAsync(
            "teacher-1",
            new BatchRecordAttendanceInputViewModel
            {
                LessonIds = new List<int> { l1.Id, l2.Id },
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        var charges = await context.LessonCharges.OrderBy(lc => lc.LessonId).ToListAsync();

        // 1. Dağıtım toplamı (500 + 500 = 1000) ile PaymentAmount (1200) uyuşmazsa reddedilmeli (BR-07)
        var mismatchAttempt = await paymentService.RecordStudentBatchPaymentAsync(
            "teacher-1",
            new StudentBatchPaymentViewModel
            {
                StudentId = ahmet.Id,
                PaymentAmount = 1200m,
                AutoDistributeOldestFirst = false,
                Allocations = new List<PaymentAllocationInputItemViewModel>
                {
                    new() { LessonChargeId = charges[0].Id, IsSelected = true, AllocatedAmount = 500m },
                    new() { LessonChargeId = charges[1].Id, IsSelected = true, AllocatedAmount = 500m }
                }
            });
        Assert.False(mismatchAttempt.Succeeded);

        // 2. Tek bir derse kalan borcundan (1000 TL) fazla (1100 TL) dağıtılmaya çalışılırsa reddedilmeli (BR-07)
        var exceedSingleChargeAttempt = await paymentService.RecordStudentBatchPaymentAsync(
            "teacher-1",
            new StudentBatchPaymentViewModel
            {
                StudentId = ahmet.Id,
                PaymentAmount = 1500m,
                AutoDistributeOldestFirst = false,
                Allocations = new List<PaymentAllocationInputItemViewModel>
                {
                    new() { LessonChargeId = charges[0].Id, IsSelected = true, AllocatedAmount = 1100m },
                    new() { LessonChargeId = charges[1].Id, IsSelected = true, AllocatedAmount = 400m }
                }
            });
        Assert.False(exceedSingleChargeAttempt.Succeeded);

        // 3. Tutarlı manuel dağıtım (1. derse 400 TL, 2. derse 700 TL -> Toplam 1100 TL) başarılı olmalı
        var validManual = await paymentService.RecordStudentBatchPaymentAsync(
            "teacher-1",
            new StudentBatchPaymentViewModel
            {
                StudentId = ahmet.Id,
                PaymentAmount = 1100m,
                AutoDistributeOldestFirst = false,
                Method = PaymentMethod.Card,
                Allocations = new List<PaymentAllocationInputItemViewModel>
                {
                    new() { LessonChargeId = charges[0].Id, IsSelected = true, AllocatedAmount = 400m },
                    new() { LessonChargeId = charges[1].Id, IsSelected = true, AllocatedAmount = 700m }
                }
            });

        Assert.True(validManual.Succeeded);

        var d1 = await scheduleService.GetLessonDetailsAsync("teacher-1", l1.Id);
        var d2 = await scheduleService.GetLessonDetailsAsync("teacher-1", l2.Id);
        Assert.Equal(600m, d1!.RemainingBalance);
        Assert.Equal(300m, d2!.RemainingBalance);
    }
}

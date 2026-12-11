using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class AttendanceWithPaymentTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task RecordAttendanceWithOptionalPaymentAsync_BroughtNoPayment_CreatesChargeOnlyAndLeavesDebtOpen()
    {
        await using var context = CreateDbContext(nameof(RecordAttendanceWithOptionalPaymentAsync_BroughtNoPayment_CreatesChargeOnlyAndLeavesDebtOpen));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var lesson = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 10, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);

        var result = await scheduleService.RecordAttendanceWithOptionalPaymentAsync(
            "teacher-1",
            new RecordAttendanceWithPaymentInputViewModel
            {
                LessonId = lesson.Id,
                BroughtPayment = false
            });

        Assert.True(result.Succeeded);
        Assert.Equal(LessonAttendanceStatus.Attended, result.Lesson!.AttendanceStatus);
        Assert.Equal(LessonStatus.Completed, result.Lesson.Status);
        Assert.Equal(1, await context.LessonCharges.CountAsync());
        Assert.Equal(0, await context.Payments.CountAsync());

        var details = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.Equal(1000m, details!.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.Unpaid, details.PaymentStatus);
    }

    [Fact]
    public async Task RecordAttendanceWithOptionalPaymentAsync_BroughtPartialOrMoreThanTodaysFee_DistributesFifoAcrossOpenDebts()
    {
        await using var context = CreateDbContext(nameof(RecordAttendanceWithOptionalPaymentAsync_BroughtPartialOrMoreThanTodaysFee_DistributesFifoAcrossOpenDebts));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Demir" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        // 1. Ders (9 Kasım - 1000 TL): Önceki haftadan ödenmemiş açık borç
        var oldLesson = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 9, 14, 0, 0, DateTimeKind.Utc));
        // 2. Ders (16 Kasım - 1000 TL): Bugünkü ders
        var todayLesson = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 16, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(oldLesson, todayLesson);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);

        // 1. Ders için öğrenci geldi, para getirmedi -> 1000 TL açık borç
        await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-1", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = oldLesson.Id,
            BroughtPayment = false
        });

        // 2. Ders için öğrenci geldi ve önceki borcuyla birlikte 1.700 TL getirdi!
        var todayResult = await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-1", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = todayLesson.Id,
            BroughtPayment = true,
            PaymentAmount = 1700m,
            PaymentMethod = PaymentMethod.Cash,
            Note = "Geçen hafta + bugünden kısmi"
        });

        Assert.True(todayResult.Succeeded);
        Assert.Equal(1, await context.Payments.CountAsync());
        Assert.Equal(2, await context.PaymentAllocations.CountAsync());

        // FIFO: Eski ders 1000 TL (Tam Ödendi), bugünkü ders 700 TL (Kısmi Ödendi, 300 TL borç kaldı)
        var oldDetails = await scheduleService.GetLessonDetailsAsync("teacher-1", oldLesson.Id);
        var todayDetails = await scheduleService.GetLessonDetailsAsync("teacher-1", todayLesson.Id);

        Assert.Equal(LessonPaymentStatus.Paid, oldDetails!.PaymentStatus);
        Assert.Equal(0m, oldDetails.RemainingBalance);

        Assert.Equal(LessonPaymentStatus.PartiallyPaid, todayDetails!.PaymentStatus);
        Assert.Equal(700m, todayDetails.PaidAmount);
        Assert.Equal(300m, todayDetails.RemainingBalance);
    }

    [Fact]
    public async Task RecordAttendanceWithOptionalPaymentAsync_OverpaymentDoesNotMutateAttendance_AndBlocksDuplicateSubmitWhileAllowingAuthorizedCorrection()
    {
        await using var context = CreateDbContext(nameof(RecordAttendanceWithOptionalPaymentAsync_OverpaymentDoesNotMutateAttendance_AndBlocksDuplicateSubmitWhileAllowingAuthorizedCorrection));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Kaya" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var lesson = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 10, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);

        // 1. Başka öğretmen işlem yapamaz (BR-14)
        var unauthorized = await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-2", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = lesson.Id,
            BroughtPayment = false
        });
        Assert.False(unauthorized.Succeeded);

        // 2. Toplam borcu (1000 TL) aşan 1500 TL girildiğinde işlem tamamen reddedilmeli; yoklama da kaydedilmemeli!
        var overpay = await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-1", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = lesson.Id,
            BroughtPayment = true,
            PaymentAmount = 1500m
        });
        Assert.False(overpay.Succeeded);
        var reloadedAfterFail = await context.Lessons.FirstAsync(l => l.Id == lesson.Id);
        Assert.Equal(LessonAttendanceStatus.Pending, reloadedAfterFail.AttendanceStatus);
        Assert.Equal(0, await context.LessonCharges.CountAsync());
        Assert.Equal(0, await context.Payments.CountAsync());

        // 3. Geçerli işlem: Geldi + Para getirmedi
        var valid = await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-1", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = lesson.Id,
            BroughtPayment = false
        });
        Assert.True(valid.Succeeded);

        // 4. Mükerrer gönderim koruması: Aynı ders için modal ikinci kez gönderilirse reddedilmeli (çift tahakkuk/tahsilat yok)
        var duplicateSubmit = await scheduleService.RecordAttendanceWithOptionalPaymentAsync("teacher-1", new RecordAttendanceWithPaymentInputViewModel
        {
            LessonId = lesson.Id,
            BroughtPayment = true,
            PaymentAmount = 1000m
        });
        Assert.False(duplicateSubmit.Succeeded);
        Assert.Equal(1, await context.LessonCharges.CountAsync());
        Assert.Equal(0, await context.Payments.CountAsync());

        // 5. Yetkili sonradan yoklama düzeltmesi (RecordAttendanceAsync) hâlâ çalışmalı (ör. yanlışlıkla Geldi işaretlenen ödenmemiş dersi Gelmedi olarak düzeltme)
        var authorizedCorrection = await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lesson.Id,
            AttendanceStatus = LessonAttendanceStatus.Absent,
            FeeDecision = LessonFeeDecision.Waive,
            AttendanceNote = "Yanlış işaretlenmişti, öğrenci gelmedi"
        });
        Assert.True(authorizedCorrection.Succeeded);
        Assert.Equal(LessonAttendanceStatus.Absent, authorizedCorrection.Lesson!.AttendanceStatus);
    }
}

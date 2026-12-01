using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class PaymentHistoryAndCorrectionTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task GetPaymentHistoryAsync_FiltersByStudentDateRangeMethodAndVoidStatus_AndEnforcesTeacherIsolation()
    {
        await using var context = CreateDbContext(nameof(GetPaymentHistoryAsync_FiltersByStudentDateRangeMethodAndVoidStatus_AndEnforcesTeacherIsolation));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var elif = new Student { TeacherId = "teacher-1", FirstName = "Elif", LastName = "Kaya" };
        var otherStudent = new Student { TeacherId = "teacher-2", FirstName = "Zeynep", LastName = "Demir" };

        var math1 = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        var math2 = new Subject { TeacherId = "teacher-2", Name = "Matematik", IsDefault = true };

        context.Students.AddRange(ahmet, elif, otherStudent);
        context.Subjects.AddRange(math1, math2);
        await context.SaveChangesAsync();

        var ahmetMath = new StudentSubject { StudentId = ahmet.Id, SubjectId = math1.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        var elifMath = new StudentSubject { StudentId = elif.Id, SubjectId = math1.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        var otherMath = new StudentSubject { StudentId = otherStudent.Id, SubjectId = math2.Id, HourlyRate = 1500m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.AddRange(ahmetMath, elifMath, otherMath);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(ahmetMath, new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(elifMath, new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc));
        var l3 = Lesson.CreateFromStudentSubject(otherMath, new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2, l3);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.BatchRecordAttendanceAsync("teacher-1", new BatchRecordAttendanceInputViewModel
        {
            LessonIds = new List<int> { l1.Id, l2.Id },
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        await scheduleService.RecordAttendanceAsync("teacher-2", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l3.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });

        var p1 = await paymentService.RecordFullLessonPaymentAsync("teacher-1", new RecordFullLessonPaymentInputViewModel
        {
            LessonId = l1.Id,
            Method = PaymentMethod.Cash,
            Note = "Kasım başı nakit"
        });
        var p2 = await paymentService.RecordFullLessonPaymentAsync("teacher-1", new RecordFullLessonPaymentInputViewModel
        {
            LessonId = l2.Id,
            Method = PaymentMethod.BankTransfer,
            Note = "Kasım ortası EFT"
        });
        await paymentService.RecordFullLessonPaymentAsync("teacher-2", new RecordFullLessonPaymentInputViewModel
        {
            LessonId = l3.Id,
            Method = PaymentMethod.Card
        });

        // Tarih filtresini test etmek için ödeme tarihlerini farklı günlere alalım
        p1.Payment!.ReceivedAtUtc = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
        p2.Payment!.ReceivedAtUtc = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 1. Tüm filtreler boş: teacher-1 yalnızca kendi 2 ödemesini görmeli (2200 TL)
        var allHistory = await paymentService.GetPaymentHistoryAsync("teacher-1");
        Assert.Equal(2, allHistory.Payments.Count);
        Assert.Equal(2200m, allHistory.FilteredActiveTotalAmount);

        // 2. Öğrenciye göre filtrele (Ahmet -> 1000 TL) (FR-077)
        var ahmetOnly = await paymentService.GetPaymentHistoryAsync("teacher-1", studentId: ahmet.Id);
        Assert.Single(ahmetOnly.Payments);
        Assert.Equal(1000m, ahmetOnly.FilteredActiveTotalAmount);

        // 3. Tarih aralığına göre filtrele (10–20 Kasım -> yalnızca Elif 1200 TL) (FR-077)
        var dateFiltered = await paymentService.GetPaymentHistoryAsync(
            "teacher-1",
            startDate: new DateOnly(2026, 11, 10),
            endDate: new DateOnly(2026, 11, 20));
        var singleDateItem = Assert.Single(dateFiltered.Payments);
        Assert.Equal(elif.Id, singleDateItem.StudentId);
        Assert.Equal(1200m, dateFiltered.FilteredActiveTotalAmount);

        // 4. Ödeme yöntemine göre filtrele (Nakit -> yalnızca Ahmet)
        var cashOnly = await paymentService.GetPaymentHistoryAsync("teacher-1", method: PaymentMethod.Cash);
        Assert.Single(cashOnly.Payments);
        Assert.Equal(PaymentMethod.Cash, cashOnly.Payments[0].Method);
    }

    [Fact]
    public async Task VoidPaymentAsync_MarksPaymentVoided_ReopensStudentBalance_AndWritesAuditLog()
    {
        await using var context = CreateDbContext(nameof(VoidPaymentAsync_MarksPaymentVoided_ReopensStudentBalance_AndWritesAuditLog));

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
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lesson.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });

        var paid = await paymentService.RecordFullLessonPaymentAsync("teacher-1", new RecordFullLessonPaymentInputViewModel
        {
            LessonId = lesson.Id,
            Method = PaymentMethod.Cash
        });
        Assert.True(paid.Succeeded);

        // Başka öğretmen iptal edemez (BR-14)
        var unauthorizedVoid = await paymentService.VoidPaymentAsync("teacher-2", new VoidPaymentInputViewModel
        {
            PaymentId = paid.Payment!.Id,
            Reason = "Yetkisiz iptal denemesi"
        });
        Assert.False(unauthorizedVoid.Succeeded);

        // Kendi öğretmeni gerekçeyle iptal ediyor (FR-080, FR-081, BR-09)
        var voidResult = await paymentService.VoidPaymentAsync("teacher-1", new VoidPaymentInputViewModel
        {
            PaymentId = paid.Payment.Id,
            Reason = "Yanlış öğrenciye kaydedilmişti"
        });
        Assert.True(voidResult.Succeeded);
        Assert.True(voidResult.Payment!.IsVoided);

        // Ödeme silinmemiş olmalı, iptal durumu ve denetim izi korunmalı
        Assert.Equal(1, await context.Payments.CountAsync());
        var auditLog = Assert.Single(await context.AuditLogs.Where(a => a.EntityType == "Payment" && a.EntityId == paid.Payment.Id).ToListAsync());
        Assert.Equal("PaymentVoided", auditLog.Action);
        Assert.Contains("Yanlış öğrenciye kaydedilmişti", auditLog.ChangeSummary);

        // İptal sonrası ders borcu yeniden 1000 TL (Unpaid) olarak açılmalı
        var lessonDetails = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.Equal(0m, lessonDetails!.PaidAmount);
        Assert.Equal(1000m, lessonDetails.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.Unpaid, lessonDetails.PaymentStatus);

        // İptalleri gizle filtresiyle ödeme geçmişinde aktif tahsilat 0 TL görünmeli
        var activeOnlyHistory = await paymentService.GetPaymentHistoryAsync("teacher-1", includeVoided: false);
        Assert.Empty(activeOnlyHistory.Payments);
        Assert.Equal(0m, activeOnlyHistory.FilteredActiveTotalAmount);
    }

    [Fact]
    public async Task CorrectPaymentAsync_SupportsMetadataUpdateAndControlledAmountCorrectionWithAuditTrail()
    {
        await using var context = CreateDbContext(nameof(CorrectPaymentAsync_SupportsMetadataUpdateAndControlledAmountCorrectionWithAuditTrail));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Demir" };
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
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lesson.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });

        // Başlangıçta 800 TL Nakit kısmi ödeme kaydedelim
        var initialPayment = await paymentService.RecordLessonPaymentAsync("teacher-1", new RecordLessonPaymentInputViewModel
        {
            LessonId = lesson.Id,
            Amount = 800m,
            Method = PaymentMethod.Cash,
            Note = "İlk giriş"
        });
        Assert.True(initialPayment.Succeeded);

        // 1. Yöntem ve not düzeltmesi (Tutar aynı: 800 TL, Yöntem: Nakit -> Havale/EFT)
        var metadataCorrection = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = initialPayment.Payment!.Id,
            NewAmount = 800m,
            NewMethod = PaymentMethod.BankTransfer,
            NewNote = "Dekont doğrulandı",
            Reason = "Ödeme aslında EFT ile gelmişti"
        });

        Assert.True(metadataCorrection.Succeeded);
        Assert.Equal(initialPayment.Payment.Id, metadataCorrection.Payment!.Id);
        Assert.Equal(PaymentMethod.BankTransfer, metadataCorrection.Payment.Method);
        Assert.Contains(await context.AuditLogs.ToListAsync(), a => a.Action == "PaymentMetadataUpdated" && a.EntityId == initialPayment.Payment.Id);

        // 2. Kapasiteyi aşan tutar düzeltmesi (1000 TL ders için 1200 TL) reddedilmeli (BR-07)
        var overCapacity = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = initialPayment.Payment.Id,
            NewAmount = 1200m,
            NewMethod = PaymentMethod.BankTransfer,
            Reason = "Fazla tutar denemesi"
        });
        Assert.False(overCapacity.Succeeded);

        // 3. Tutar düzeltmesi (800 TL -> 600 TL): Eski kayıt iptal (Void) edilip yeni 600 TL kayıt oluşturulmalı ve her ikisine AuditLog yazılmalı (FR-080, FR-081)
        var amountCorrection = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = initialPayment.Payment.Id,
            NewAmount = 600m,
            NewMethod = PaymentMethod.BankTransfer,
            NewNote = "Düzeltilmiş tutar",
            Reason = "Dekontta 600 TL olduğu görüldü"
        });

        Assert.True(amountCorrection.Succeeded);
        Assert.NotEqual(initialPayment.Payment.Id, amountCorrection.Payment!.Id);
        Assert.Equal(600m, amountCorrection.Payment.Amount);

        var oldReloaded = await context.Payments.FirstAsync(p => p.Id == initialPayment.Payment.Id);
        Assert.True(oldReloaded.IsVoided);

        // Ders kalan borcu 1000 - 600 = 400 TL olmalı
        var lessonDetails = await scheduleService.GetLessonDetailsAsync("teacher-1", lesson.Id);
        Assert.Equal(600m, lessonDetails!.PaidAmount);
        Assert.Equal(400m, lessonDetails.RemainingBalance);
        Assert.Equal(LessonPaymentStatus.PartiallyPaid, lessonDetails.PaymentStatus);

        var correctionLogs = await context.AuditLogs
            .Where(a => a.Action == "PaymentCorrected")
            .ToListAsync();
        Assert.Equal(2, correctionLogs.Count);
    }
}

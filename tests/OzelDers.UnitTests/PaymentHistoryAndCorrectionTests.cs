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

    [Fact]
    public async Task GetPaymentHistoryAsync_ComputesHistoricalBeforeAfterBalancesWithInterleavedAccruals_AndSupportsPagination()
    {
        await using var context = CreateDbContext(nameof(GetPaymentHistoryAsync_ComputesHistoricalBeforeAfterBalancesWithInterleavedAccruals_AndSupportsPagination));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        // 1. Ders tahakkuku: 2 Kasım -> 1200 TL
        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l1.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        var c1 = await context.LessonCharges.FirstAsync(lc => lc.LessonId == l1.Id);
        c1.AccruedAtUtc = new DateTime(2026, 11, 2, 11, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 1. Ödeme: 3 Kasım -> 600 TL (Öncesi: 1200, Yapılan: 600, Sonrası: 600)
        var p1 = await paymentService.RecordLessonPaymentAsync("teacher-1", new RecordLessonPaymentInputViewModel
        {
            LessonId = l1.Id,
            Amount = 600m,
            Method = PaymentMethod.Cash
        });
        p1.Payment!.ReceivedAtUtc = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // Arada 2. Ders tahakkuku: 9 Kasım -> +1200 TL (Artık öğrencinin borcu 600 + 1200 = 1800 TL)
        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l2.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        var c2 = await context.LessonCharges.FirstAsync(lc => lc.LessonId == l2.Id);
        c2.AccruedAtUtc = new DateTime(2026, 11, 9, 11, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 2. Ödeme: 10 Kasım -> 1000 TL (Öncesi: 1800, Yapılan: 1000, Sonrası: 800)
        var p2 = await paymentService.RecordStudentBatchPaymentAsync("teacher-1", new StudentBatchPaymentViewModel
        {
            StudentId = ahmet.Id,
            PaymentAmount = 1000m,
            AutoDistributeOldestFirst = true,
            Method = PaymentMethod.BankTransfer
        });
        p2.Payment!.ReceivedAtUtc = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        var history = await paymentService.GetPaymentHistoryAsync("teacher-1", page: 1, pageSize: 15);

        // 3 genel finansal kart toplamı
        Assert.Equal(2400m, history.TotalAccruedAmount);
        Assert.Equal(1600m, history.TotalCollectedAmount);
        Assert.Equal(800m, history.TotalReceivableAmount);
        Assert.Equal(2, history.TotalMatchingCount);

        // En yeniden en eskiye sıralı: [0] = p2 (10 Kasım), [1] = p1 (3 Kasım)
        Assert.Equal(p2.Payment.Id, history.Payments[0].PaymentId);
        Assert.Equal(1800m, history.Payments[0].BalanceBeforePayment);
        Assert.Equal(1000m, history.Payments[0].Amount);
        Assert.Equal(800m, history.Payments[0].BalanceAfterPayment);

        Assert.Equal(p1.Payment.Id, history.Payments[1].PaymentId);
        Assert.Equal(1200m, history.Payments[1].BalanceBeforePayment);
        Assert.Equal(600m, history.Payments[1].Amount);
        Assert.Equal(600m, history.Payments[1].BalanceAfterPayment);
    }

    [Fact]
    public async Task CorrectPaymentAsync_PastPaymentDecreaseAndIncrease_UpdatesSubsequentHistoricalBalancesWithoutMutatingSubsequentPayments()
    {
        await using var context = CreateDbContext(nameof(CorrectPaymentAsync_PastPaymentDecreaseAndIncrease_UpdatesSubsequentHistoricalBalancesWithoutMutatingSubsequentPayments));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l1.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        var c1 = await context.LessonCharges.FirstAsync(lc => lc.LessonId == l1.Id);
        c1.AccruedAtUtc = new DateTime(2026, 11, 2, 11, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 1. Ödeme: 3 Kasım -> 600 TL
        var p1 = await paymentService.RecordLessonPaymentAsync("teacher-1", new RecordLessonPaymentInputViewModel
        {
            LessonId = l1.Id,
            Amount = 600m,
            Method = PaymentMethod.Cash
        });
        p1.Payment!.ReceivedAtUtc = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 2. Ders tahakkuku: 9 Kasım -> +1200 TL
        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l2.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        var c2 = await context.LessonCharges.FirstAsync(lc => lc.LessonId == l2.Id);
        c2.AccruedAtUtc = new DateTime(2026, 11, 9, 11, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();

        // 2. Ödeme: 10 Kasım -> 1000 TL
        var p2Date = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        var p2 = await paymentService.RecordStudentBatchPaymentAsync("teacher-1", new StudentBatchPaymentViewModel
        {
            StudentId = ahmet.Id,
            PaymentAmount = 1000m,
            AutoDistributeOldestFirst = true,
            Method = PaymentMethod.BankTransfer
        });
        p2.Payment!.ReceivedAtUtc = p2Date;
        await context.SaveChangesAsync();

        // Önizleme kontrolü: başka öğretmen erişememeli
        var unauthorizedPreview = await paymentService.GetPaymentCorrectionPreviewAsync("teacher-2", p1.Payment.Id);
        Assert.Null(unauthorizedPreview);

        var preview = await paymentService.GetPaymentCorrectionPreviewAsync("teacher-1", p1.Payment.Id);
        Assert.NotNull(preview);
        Assert.True(preview.HasSubsequentPayments);
        Assert.Equal(1, preview.SubsequentActivePaymentsCount);
        Assert.Equal(2400m, preview.StudentTotalAccrued);
        Assert.Equal(1000m, preview.StudentOtherActivePaymentsTotal);
        Assert.Equal(800m, preview.StudentCurrentRemainingDebt);
        // Lesson 1 (1200 TL) üzerinde p2'nin 600 TL dağıtımı olduğu için güvenli üst sınır 600 TL'dir
        Assert.Equal(600m, preview.MaxSafeCorrectableAmount);

        // 1) Geçmiş ödemeyi azaltma: 600 TL -> 400 TL
        var decreased = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = p1.Payment.Id,
            NewAmount = 400m,
            NewMethod = PaymentMethod.Cash,
            Reason = "Nakit makbuzda 400 TL olduğu görüldü"
        });
        Assert.True(decreased.Succeeded);

        // Sonraki ödemenin gerçek tutarı, tarihi ve yöntemi değiştirilmemiş olmalı
        var p2AfterDecrease = await context.Payments.AsNoTracking().FirstAsync(p => p.Id == p2.Payment.Id);
        Assert.Equal(1000m, p2AfterDecrease.Amount);
        Assert.Equal(p2Date, p2AfterDecrease.ReceivedAtUtc);
        Assert.Equal(PaymentMethod.BankTransfer, p2AfterDecrease.Method);
        Assert.False(p2AfterDecrease.IsVoided);

        var historyAfterDecrease = await paymentService.GetPaymentHistoryAsync("teacher-1", includeVoided: false);
        Assert.Equal(2, historyAfterDecrease.Payments.Count);
        Assert.Equal(2400m, historyAfterDecrease.TotalAccruedAmount);
        Assert.Equal(1400m, historyAfterDecrease.TotalCollectedAmount);
        Assert.Equal(1000m, historyAfterDecrease.TotalReceivableAmount);

        // [0] = p2 (10 Kasım): Önceki borç 1200 - 400 + 1200 = 2000, Yapılan 1000, Sonrası 1000
        Assert.Equal(p2.Payment.Id, historyAfterDecrease.Payments[0].PaymentId);
        Assert.Equal(2000m, historyAfterDecrease.Payments[0].BalanceBeforePayment);
        Assert.Equal(1000m, historyAfterDecrease.Payments[0].BalanceAfterPayment);

        // [1] = düzeltilmiş p1 (3 Kasım): Öncesi 1200, Yapılan 400, Sonrası 800
        Assert.Equal(decreased.Payment!.Id, historyAfterDecrease.Payments[1].PaymentId);
        Assert.Equal(1200m, historyAfterDecrease.Payments[1].BalanceBeforePayment);
        Assert.Equal(400m, historyAfterDecrease.Payments[1].Amount);
        Assert.Equal(800m, historyAfterDecrease.Payments[1].BalanceAfterPayment);

        // 2) Sonraki ödemenin dağıtımıyla çakışan artırma (400 TL -> 900 TL) sessizce değiştirmek yerine engellenmeli
        var conflictingIncrease = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = decreased.Payment.Id,
            NewAmount = 900m,
            NewMethod = PaymentMethod.Card,
            Reason = "Çakışan artırma denemesi"
        });
        Assert.False(conflictingIncrease.Succeeded);
        Assert.Contains("çakışıyor", string.Join(" ", conflictingIncrease.Errors), StringComparison.OrdinalIgnoreCase);

        // 3) Güvenli sınır içinde artırma: 400 TL -> 550 TL (Lesson 1 açık kapasitesi 600 TL içinde)
        var increased = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = decreased.Payment.Id,
            NewAmount = 550m,
            NewMethod = PaymentMethod.Card,
            Reason = "POS slibinde 550 TL tahsil edildiği görüldü"
        });
        Assert.True(increased.Succeeded);

        var historyAfterIncrease = await paymentService.GetPaymentHistoryAsync("teacher-1", includeVoided: false);
        Assert.Equal(2400m, historyAfterIncrease.TotalAccruedAmount);
        Assert.Equal(1550m, historyAfterIncrease.TotalCollectedAmount);
        Assert.Equal(850m, historyAfterIncrease.TotalReceivableAmount);

        // [0] = p2: Öncesi 1850, Yapılan 1000, Sonrası 850
        Assert.Equal(1850m, historyAfterIncrease.Payments[0].BalanceBeforePayment);
        Assert.Equal(850m, historyAfterIncrease.Payments[0].BalanceAfterPayment);

        // [1] = düzeltilmiş p1: Öncesi 1200, Yapılan 550, Sonrası 650
        Assert.Equal(1200m, historyAfterIncrease.Payments[1].BalanceBeforePayment);
        Assert.Equal(550m, historyAfterIncrease.Payments[1].Amount);
        Assert.Equal(650m, historyAfterIncrease.Payments[1].BalanceAfterPayment);

        // AuditLogs kontrolü (her iki geçerli düzeltme için 2'şer kayıt = 4 PaymentCorrected kaydı)
        var auditCount = await context.AuditLogs.CountAsync(a => a.Action == "PaymentCorrected");
        Assert.Equal(4, auditCount);
    }

    [Fact]
    public async Task CorrectPaymentAsync_ExceedingStudentTotalAccrual_1300Over1200_RejectsWithExactExcessAndLeavesDbUntouched()
    {
        await using var context = CreateDbContext(nameof(CorrectPaymentAsync_ExceedingStudentTotalAccrual_1300Over1200_RejectsWithExactExcessAndLeavesDbUntouched));

        var zeynep = new Student { TeacherId = "teacher-1", FirstName = "Zeynep", LastName = "Demir" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        context.Students.Add(zeynep);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = zeynep.Id, SubjectId = math.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 5, 14, 0, 0, DateTimeKind.Utc));
        context.Lessons.Add(l1);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = l1.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });

        // 1.200 TL tahakkuk üzerine 500 TL + 600 TL = 1.100 TL ödeme
        var p1 = await paymentService.RecordLessonPaymentAsync("teacher-1", new RecordLessonPaymentInputViewModel
        {
            LessonId = l1.Id,
            Amount = 500m,
            Method = PaymentMethod.Cash
        });
        var p2 = await paymentService.RecordLessonPaymentAsync("teacher-1", new RecordLessonPaymentInputViewModel
        {
            LessonId = l1.Id,
            Amount = 600m,
            Method = PaymentMethod.BankTransfer
        });
        Assert.True(p1.Succeeded && p2.Succeeded);

        // 2. ödemeyi 600 TL -> 800 TL yapmaya çalışınca toplam 1.300 TL > 1.200 TL (100 TL fazla tahsilat)
        var overAttempt = await paymentService.CorrectPaymentAsync("teacher-1", new CorrectPaymentInputViewModel
        {
            PaymentId = p2.Payment!.Id,
            NewAmount = 800m,
            NewMethod = PaymentMethod.BankTransfer,
            Reason = "Hatalı fazla tutar denemesi"
        });

        Assert.False(overAttempt.Succeeded);
        var errorText = string.Join(" ", overAttempt.Errors);
        Assert.Contains("fazla tahsilat", errorText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("100", errorText);

        // Veritabanında hiçbir kısmi değişiklik olmamış olmalı
        var activePayments = await context.Payments.Where(p => !p.VoidedAtUtc.HasValue).ToListAsync();
        Assert.Equal(2, activePayments.Count);
        Assert.Equal(1100m, activePayments.Sum(p => p.Amount));
        Assert.Equal(0, await context.AuditLogs.CountAsync(a => a.Action == "PaymentCorrected"));
    }
}

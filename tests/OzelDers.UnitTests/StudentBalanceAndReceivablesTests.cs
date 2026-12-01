using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class StudentBalanceAndReceivablesTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task GetTeacherReceivablesSummaryAsync_CalculatesAccruedMinusCollectedEqualsRemaining_PerStudentAndTotal()
    {
        await using var context = CreateDbContext(nameof(GetTeacherReceivablesSummaryAsync_CalculatesAccruedMinusCollectedEqualsRemaining_PerStudentAndTotal));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var elif = new Student { TeacherId = "teacher-1", FirstName = "Elif", LastName = "Kaya" };
        var can = new Student { TeacherId = "teacher-1", FirstName = "Can", LastName = "Demir" };
        var otherTeacherStudent = new Student { TeacherId = "teacher-2", FirstName = "Zeynep", LastName = "Çelik" };

        var math1 = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        var math2 = new Subject { TeacherId = "teacher-2", Name = "Matematik", IsDefault = true };

        context.Students.AddRange(ahmet, elif, can, otherTeacherStudent);
        context.Subjects.AddRange(math1, math2);
        await context.SaveChangesAsync();

        var ahmetMath = new StudentSubject { StudentId = ahmet.Id, SubjectId = math1.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        var elifMath = new StudentSubject { StudentId = elif.Id, SubjectId = math1.Id, HourlyRate = 1500m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        var canMath = new StudentSubject { StudentId = can.Id, SubjectId = math1.Id, HourlyRate = 900m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        var otherMath = new StudentSubject { StudentId = otherTeacherStudent.Id, SubjectId = math2.Id, HourlyRate = 2000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.AddRange(ahmetMath, elifMath, canMath, otherMath);
        await context.SaveChangesAsync();

        // Ahmet: 2 ders (1000 + 1000 = 2000 TL tahakkuk), 600 TL kısmi ödeme -> 1400 TL kalan borç
        var ahmetL1 = Lesson.CreateFromStudentSubject(ahmetMath, new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc));
        var ahmetL2 = Lesson.CreateFromStudentSubject(ahmetMath, new DateTime(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc));

        // Elif: 1 ders (1500 TL tahakkuk), 1500 TL tam ödeme -> 0 TL kalan borç
        var elifL1 = Lesson.CreateFromStudentSubject(elifMath, new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc));

        // Can: 1 ders (900 TL tahakkuk), 0 TL ödeme -> 900 TL kalan borç
        var canL1 = Lesson.CreateFromStudentSubject(canMath, new DateTime(2026, 11, 12, 14, 0, 0, DateTimeKind.Utc));

        // Başka öğretmenin öğrencisi: 2000 TL tahakkuk (teacher-1 toplamlarına karışmamalı)
        var otherL1 = Lesson.CreateFromStudentSubject(otherMath, new DateTime(2026, 11, 10, 14, 0, 0, DateTimeKind.Utc));

        context.Lessons.AddRange(ahmetL1, ahmetL2, elifL1, canL1, otherL1);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.BatchRecordAttendanceAsync(
            "teacher-1",
            new BatchRecordAttendanceInputViewModel
            {
                LessonIds = new List<int> { ahmetL1.Id, ahmetL2.Id, elifL1.Id, canL1.Id },
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        await scheduleService.RecordAttendanceAsync(
            "teacher-2",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = otherL1.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        await paymentService.RecordLessonPaymentAsync(
            "teacher-1",
            new RecordLessonPaymentInputViewModel
            {
                LessonId = ahmetL1.Id,
                Amount = 600m,
                Method = PaymentMethod.Cash
            });

        await paymentService.RecordFullLessonPaymentAsync(
            "teacher-1",
            new RecordFullLessonPaymentInputViewModel
            {
                LessonId = elifL1.Id,
                Method = PaymentMethod.BankTransfer
            });

        // 1. Tüm öğrenciler için genel bakiye özeti:
        // Toplam Tahakkuk = 2000 (Ahmet) + 1500 (Elif) + 900 (Can) = 4400 TL
        // Toplam Tahsilat = 600 (Ahmet) + 1500 (Elif) + 0 (Can) = 2100 TL
        // Toplam Kalan Alacak = 4400 - 2100 = 2300 TL (1400 Ahmet + 900 Can)
        var summary = await paymentService.GetTeacherReceivablesSummaryAsync("teacher-1");

        Assert.Equal(4400m, summary.TotalAccruedAmount);
        Assert.Equal(2100m, summary.TotalCollectedAmount);
        Assert.Equal(2300m, summary.TotalReceivableAmount);
        Assert.Equal(summary.TotalAccruedAmount - summary.TotalCollectedAmount, summary.TotalReceivableAmount);
        Assert.Equal(2, summary.TotalStudentsWithOpenBalanceCount);
        Assert.Equal(3, summary.TotalOpenLessonChargesCount); // Ahmet'in 2 dersi (1 kısmi, 1 ödenmemiş) + Can'ın 1 dersi
        Assert.Equal(3, summary.StudentBalances.Count);

        var ahmetBalance = summary.StudentBalances.Single(b => b.StudentId == ahmet.Id);
        Assert.Equal(2000m, ahmetBalance.TotalAccruedAmount);
        Assert.Equal(600m, ahmetBalance.TotalPaidAmount);
        Assert.Equal(1400m, ahmetBalance.RemainingBalance);
        Assert.Equal(ahmetBalance.TotalAccruedAmount - ahmetBalance.TotalPaidAmount, ahmetBalance.RemainingBalance);

        var elifBalance = summary.StudentBalances.Single(b => b.StudentId == elif.Id);
        Assert.Equal(1500m, elifBalance.TotalAccruedAmount);
        Assert.Equal(1500m, elifBalance.TotalPaidAmount);
        Assert.Equal(0m, elifBalance.RemainingBalance);
        Assert.False(elifBalance.HasOpenBalance);

        // 2. Yalnızca açık borcu olan öğrencileri filtrele (FR-135)
        var openOnly = await paymentService.GetTeacherReceivablesSummaryAsync("teacher-1", onlyWithOpenBalance: true);
        Assert.Equal(2, openOnly.StudentBalances.Count);
        Assert.DoesNotContain(openOnly.StudentBalances, b => b.StudentId == elif.Id);
    }

    [Fact]
    public async Task GetStudentDetailsAsync_ExposesAccurateStudentBalanceAndRecentPayments_AndExcludesWaivedCharges()
    {
        await using var context = CreateDbContext(nameof(GetStudentDetailsAsync_ExposesAccurateStudentBalanceAndRecentPayments_AndExcludesWaivedCharges));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };

        context.Students.Add(ahmet);
        context.Subjects.Add(math);
        await context.SaveChangesAsync();

        var enrollment = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        context.StudentSubjects.Add(enrollment);
        await context.SaveChangesAsync();

        var l1 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 9, 10, 0, 0, DateTimeKind.Utc));
        var l2 = Lesson.CreateFromStudentSubject(enrollment, new DateTime(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc));
        context.Lessons.AddRange(l1, l2);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);
        var studentService = new StudentService(context);

        // l1: Geldi -> 1000 TL tahakkuk
        await scheduleService.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = l1.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended
            });

        // l2: Gelmedi, önce Charge yapıldı sonra Waive (Muaf) yapıldı -> Borca dahil edilmemeli!
        await scheduleService.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = l2.Id,
                AttendanceStatus = LessonAttendanceStatus.Absent,
                FeeDecision = LessonFeeDecision.Charge
            });
        await scheduleService.SetLessonFeeDecisionAsync(
            "teacher-1",
            new SetLessonFeeDecisionInputViewModel
            {
                LessonId = l2.Id,
                FeeDecision = LessonFeeDecision.Waive,
                Reason = "Muaf tutuldu"
            });

        // l1 için 400 TL kısmi ödeme kaydedelim
        await paymentService.RecordLessonPaymentAsync(
            "teacher-1",
            new RecordLessonPaymentInputViewModel
            {
                LessonId = l1.Id,
                Amount = 400m,
                Method = PaymentMethod.Cash,
                Note = "Nakit kısmi ödeme"
            });

        var details = await studentService.GetStudentDetailsAsync("teacher-1", ahmet.Id);
        Assert.NotNull(details);
        Assert.Equal(1000m, details.TotalAccruedAmount);
        Assert.Equal(400m, details.TotalPaidAmount);
        Assert.Equal(600m, details.RemainingBalance);
        Assert.Equal(1, details.OpenChargeCount);
        var paymentItem = Assert.Single(details.RecentPayments);
        Assert.Equal(400m, paymentItem.Amount);
        Assert.Equal("Nakit kısmi ödeme", paymentItem.Note);
    }
}

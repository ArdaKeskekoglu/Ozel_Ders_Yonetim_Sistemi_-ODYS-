using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class LessonHistoryAndMissingActionsTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task GetLessonHistoryAsync_FiltersByDateStudentSubjectAttendanceAndPaymentStatus_AndExcludesFutureUnverifiedLessons()
    {
        await using var context = CreateDbContext(nameof(GetLessonHistoryAsync_FiltersByDateStudentSubjectAttendanceAndPaymentStatus_AndExcludesFutureUnverifiedLessons));

        var ahmet = new Student { TeacherId = "teacher-1", FirstName = "Ahmet", LastName = "Yılmaz" };
        var elif = new Student { TeacherId = "teacher-1", FirstName = "Elif", LastName = "Kaya" };
        var otherStudent = new Student { TeacherId = "teacher-2", FirstName = "Zeynep", LastName = "Demir" };

        var math = new Subject { TeacherId = "teacher-1", Name = "Matematik", IsDefault = true };
        var physics = new Subject { TeacherId = "teacher-1", Name = "Fizik", IsDefault = false };
        var otherMath = new Subject { TeacherId = "teacher-2", Name = "Matematik", IsDefault = true };

        context.Students.AddRange(ahmet, elif, otherStudent);
        context.Subjects.AddRange(math, physics, otherMath);
        await context.SaveChangesAsync();

        var ahmetMath = new StudentSubject { StudentId = ahmet.Id, SubjectId = math.Id, HourlyRate = 1000m, DefaultDurationMinutes = 60, WeeklyTargetCount = 2 };
        var elifPhysics = new StudentSubject { StudentId = elif.Id, SubjectId = physics.Id, HourlyRate = 1200m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        var otherEnrollment = new StudentSubject { StudentId = otherStudent.Id, SubjectId = otherMath.Id, HourlyRate = 1500m, DefaultDurationMinutes = 60, WeeklyTargetCount = 1 };
        context.StudentSubjects.AddRange(ahmetMath, elifPhysics, otherEnrollment);
        await context.SaveChangesAsync();

        var now = DateTime.UtcNow;

        // 1. Geçmiş ders (Ahmet - Matematik): Geldi ve Tam Ödendi
        var lPaid = Lesson.CreateFromStudentSubject(ahmetMath, now.AddDays(-10));
        // 2. Geçmiş ders (Ahmet - Matematik): Unutulan ders (Yoklama Bekliyor)
        var lForgotten = Lesson.CreateFromStudentSubject(ahmetMath, now.AddDays(-5));
        // 3. Geçmiş ders (Elif - Fizik): Gelmedi, Ücret Kararı Bekliyor
        var lAbsentPendingFee = Lesson.CreateFromStudentSubject(elifPhysics, now.AddDays(-3));
        // 4. Gelecek planlı ders (Ahmet - Matematik): Henüz saati gelmedi -> Geçmişte görünmemeli
        var lFuture = Lesson.CreateFromStudentSubject(ahmetMath, now.AddDays(5));
        // 5. Başka öğretmenin geçmiş dersi -> teacher-1 geçmişinde görünmemeli
        var lOtherTeacher = Lesson.CreateFromStudentSubject(otherEnrollment, now.AddDays(-4));

        context.Lessons.AddRange(lPaid, lForgotten, lAbsentPendingFee, lFuture, lOtherTeacher);
        await context.SaveChangesAsync();

        var scheduleService = new ScheduleService(context, TimeZoneInfo.Utc);
        var paymentService = new PaymentService(context, TimeZoneInfo.Utc);

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lPaid.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        await paymentService.RecordFullLessonPaymentAsync("teacher-1", new RecordFullLessonPaymentInputViewModel
        {
            LessonId = lPaid.Id,
            Method = PaymentMethod.Cash
        });

        await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lAbsentPendingFee.Id,
            AttendanceStatus = LessonAttendanceStatus.Absent
        });

        // 1. Tüm geçmiş dersler: 3 ders (lPaid, lForgotten, lAbsentPendingFee); lFuture ve lOtherTeacher hariç (FR-107)
        var allHistory = await scheduleService.GetLessonHistoryAsync("teacher-1");
        Assert.Equal(3, allHistory.Items.Count);
        Assert.Equal(1, allHistory.PendingAttendanceCount);
        Assert.Equal(1, allHistory.PendingFeeDecisionCount);
        Assert.Equal(1000m, allHistory.TotalAccruedAmount);
        Assert.Equal(0m, allHistory.TotalRemainingBalance);

        // 2. Yalnızca yoklama bekleyen (unutulan) dersler filtresi (FR-110, FR-062)
        var forgottenOnly = await scheduleService.GetLessonHistoryAsync(
            "teacher-1",
            statusFilter: LessonHistoryStatusFilter.PendingAttendance);
        var forgottenItem = Assert.Single(forgottenOnly.Items);
        Assert.Equal(lForgotten.Id, forgottenItem.LessonId);
        Assert.True(forgottenItem.IsPendingAttendanceVerification);

        // 3. Öğrenci + Ders türü + Ödeme durumu (Tam Ödendi) kombine filtresi (FR-108..FR-111)
        var paidAhmetMath = await scheduleService.GetLessonHistoryAsync(
            "teacher-1",
            studentId: ahmet.Id,
            subjectId: math.Id,
            paymentStatusFilter: LessonPaymentStatus.Paid);
        var paidItem = Assert.Single(paidAhmetMath.Items);
        Assert.Equal(lPaid.Id, paidItem.LessonId);
        Assert.Equal(LessonAttendanceStatus.Attended, paidItem.AttendanceStatus);
        Assert.Equal(LessonPaymentStatus.Paid, paidItem.PaymentStatus);

        // 4. Eksik işlem bekleyenler (ActionRequired) filtresi -> lForgotten ve lAbsentPendingFee gelmeli
        var actionRequired = await scheduleService.GetLessonHistoryAsync(
            "teacher-1",
            statusFilter: LessonHistoryStatusFilter.ActionRequired);
        Assert.Equal(2, actionRequired.Items.Count);

        // 5. Unutulan ders sonradan tamamlandığında (Geldi -> 1000 TL tahakkuk, Ödenmedi)
        // PendingAttendance listesi boşalmalı, PaymentStatus = Unpaid olarak ayrışmalı (FR-111, FR-113)
        var completeForgotten = await scheduleService.RecordAttendanceAsync("teacher-1", new RecordLessonAttendanceInputViewModel
        {
            LessonId = lForgotten.Id,
            AttendanceStatus = LessonAttendanceStatus.Attended
        });
        Assert.True(completeForgotten.Succeeded);

        var forgottenAfter = await scheduleService.GetLessonHistoryAsync(
            "teacher-1",
            statusFilter: LessonHistoryStatusFilter.PendingAttendance);
        Assert.Empty(forgottenAfter.Items);

        var unpaidHistory = await scheduleService.GetLessonHistoryAsync(
            "teacher-1",
            paymentStatusFilter: LessonPaymentStatus.Unpaid);
        var unpaidItem = Assert.Single(unpaidHistory.Items);
        Assert.Equal(lForgotten.Id, unpaidItem.LessonId);
        Assert.Equal(1000m, unpaidItem.RemainingBalance);
    }
}

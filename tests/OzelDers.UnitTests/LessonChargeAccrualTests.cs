using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.UnitTests;

public class LessonChargeAccrualTests
{
    private static ApplicationDbContext CreateDbContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task RecordAttendanceAsync_Attended_AccruesLessonChargeFromFeeSnapshot_AndPreventsDuplicateChargesOnRepeatedCalls()
    {
        await using var context = CreateDbContext(nameof(RecordAttendanceAsync_Attended_AccruesLessonChargeFromFeeSnapshot_AndPreventsDuplicateChargesOnRepeatedCalls));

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
            DefaultDurationMinutes = 90, // 1.5 saat -> 1500 TL snapshot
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

        // Sonradan öğrenci saatlik ücreti 2000 TL'ye yükselse bile tahakkuk dersin snapshot tutarından (1500 TL) oluşmalı (FR-030, FR-069, BR-04, BR-05)
        enrollment.HourlyRate = 2000m;
        await context.SaveChangesAsync();

        var service = new ScheduleService(context, TimeZoneInfo.Utc);

        // 1. kez "Öğrenci Geldi" olarak yoklama alındığında 1500 TL aktif tahakkuk oluşmalı
        var firstAttendance = await service.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended,
                AttendanceNote = "İntegral giriş"
            });

        Assert.True(firstAttendance.Succeeded);

        var chargesAfterFirst = await context.LessonCharges
            .Where(lc => lc.LessonId == lesson.Id)
            .ToListAsync();

        var singleCharge = Assert.Single(chargesAfterFirst);
        Assert.Equal(1500m, singleCharge.Amount);
        Assert.Equal(LessonChargeState.Active, singleCharge.State);

        // 2. kez aynı derse tekrar yoklama kaydedildiğinde çift tahakkuk (duplicate charge) KESİNLİKLE oluşmamalı (BR-15)
        var secondAttendance = await service.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Attended,
                AttendanceNote = "Not güncellendi"
            });

        Assert.True(secondAttendance.Succeeded);

        var chargesAfterSecond = await context.LessonCharges
            .Where(lc => lc.LessonId == lesson.Id)
            .ToListAsync();

        var stillSingleCharge = Assert.Single(chargesAfterSecond);
        Assert.Equal(singleCharge.Id, stillSingleCharge.Id);
        Assert.Equal(1500m, stillSingleCharge.Amount);
        Assert.Equal(LessonChargeState.Active, stillSingleCharge.State);
    }

    [Fact]
    public async Task AbsenceAndFeeDecisionTransitions_ControlAccrualAndWaiverWithoutDuplicateChargeRows()
    {
        await using var context = CreateDbContext(nameof(AbsenceAndFeeDecisionTransitions_ControlAccrualAndWaiverWithoutDuplicateChargeRows));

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

        var service = new ScheduleService(context, TimeZoneInfo.Utc);

        // 1. Öğrenci Gelmedi (Absent) işaretlendiğinde otomatik borç/tahakkuk oluşmamalı (BR-02, FR-066)
        await service.RecordAttendanceAsync(
            "teacher-1",
            new RecordLessonAttendanceInputViewModel
            {
                LessonId = lesson.Id,
                AttendanceStatus = LessonAttendanceStatus.Absent
            });

        Assert.Empty(await context.LessonCharges.Where(lc => lc.LessonId == lesson.Id).ToListAsync());

        // 2. Öğretmen bu devamsızlık için "Ücret Alınacak (Charge)" seçtiğinde 1200 TL tahakkuk oluşmalı (FR-067, FR-070)
        var chargeDecision = await service.SetLessonFeeDecisionAsync(
            "teacher-1",
            new SetLessonFeeDecisionInputViewModel
            {
                LessonId = lesson.Id,
                FeeDecision = LessonFeeDecision.Charge,
                Reason = "Habersiz devamsızlık"
            });
        Assert.True(chargeDecision.Succeeded);

        var activeCharge = Assert.Single(await context.LessonCharges.Where(lc => lc.LessonId == lesson.Id).ToListAsync());
        Assert.Equal(1200m, activeCharge.Amount);
        Assert.Equal(LessonChargeState.Active, activeCharge.State);

        // 3. Öğretmen sonradan kararı "Ücret Alınmayacak / Muaf (Waive)" olarak düzelttiğinde tahakkuk Waived ve 0 TL olmalı (FR-068)
        var waiveDecision = await service.SetLessonFeeDecisionAsync(
            "teacher-1",
            new SetLessonFeeDecisionInputViewModel
            {
                LessonId = lesson.Id,
                FeeDecision = LessonFeeDecision.Waive,
                Reason = "Rapor ibraz edildi, ücret muaf tutuldu"
            });
        Assert.True(waiveDecision.Succeeded);

        var waivedCharge = Assert.Single(await context.LessonCharges.Where(lc => lc.LessonId == lesson.Id).ToListAsync());
        Assert.Equal(activeCharge.Id, waivedCharge.Id);
        Assert.Equal(0m, waivedCharge.Amount);
        Assert.Equal(LessonChargeState.Waived, waivedCharge.State);
        Assert.Equal("Rapor ibraz edildi, ücret muaf tutuldu", waivedCharge.Reason);

        // 4. Tekrar Charge yapıldığında yine aynı tekil satır 1200 TL ve Active durumuna dönmeli (çift tahakkuk yok)
        var rechargeDecision = await service.SetLessonFeeDecisionAsync(
            "teacher-1",
            new SetLessonFeeDecisionInputViewModel
            {
                LessonId = lesson.Id,
                FeeDecision = LessonFeeDecision.Charge,
                Reason = "Karar yeniden güncellendi"
            });
        Assert.True(rechargeDecision.Succeeded);

        var recharged = Assert.Single(await context.LessonCharges.Where(lc => lc.LessonId == lesson.Id).ToListAsync());
        Assert.Equal(activeCharge.Id, recharged.Id);
        Assert.Equal(1200m, recharged.Amount);
        Assert.Equal(LessonChargeState.Active, recharged.State);
    }

    [Fact]
    public void LessonChargeConfiguration_EnforcesUniqueIndexOnLessonId()
    {
        using var context = CreateDbContext(nameof(LessonChargeConfiguration_EnforcesUniqueIndexOnLessonId));
        var entityType = context.Model.FindEntityType(typeof(LessonCharge));
        Assert.NotNull(entityType);

        var lessonIdIndex = entityType.GetIndexes()
            .FirstOrDefault(i => i.Properties.Count == 1 && i.Properties[0].Name == nameof(LessonCharge.LessonId));

        Assert.NotNull(lessonIdIndex);
        Assert.True(lessonIdIndex.IsUnique);
    }
}

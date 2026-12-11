using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OzelDers.Web.Data;
using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.AutoSchedule;

namespace OzelDers.Web.Services.Scheduling;

/// <summary>
/// Program taslaklarını canlı takvimi etkilemeden veritabanında saklayan, haftalık çizelge önizlemesi üreten
/// ve taslak reddetme/iptal yaşam döngüsünü yürüten servis (FR-008, FR-096..FR-101, Faz 37).
/// </summary>
public class ScheduleDraftService : IScheduleDraftService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IAutoScheduleOrchestrator _orchestrator;
    private readonly TimeZoneInfo _timeZone;

    public ScheduleDraftService(
        ApplicationDbContext dbContext,
        IAutoScheduleOrchestrator orchestrator,
        TimeZoneInfo? timeZone = null)
    {
        _dbContext = dbContext;
        _orchestrator = orchestrator;
        _timeZone = timeZone ?? ResolveTurkeyTimeZone();
    }

    public async Task<ScheduleDraftOperationResult> GenerateAndSaveDraftAsync(
        string teacherId,
        GenerateScheduleDraftInputViewModel input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var selectedIds = input.SelectedStudentSubjectIds?
            .Where(id => id > 0)
            .Distinct()
            .ToList() ?? new List<int>();

        var movableIds = input.MovableLessonIds?
            .Where(id => id > 0)
            .Distinct()
            .ToList() ?? new List<int>();

        if (selectedIds.Count == 0 && movableIds.Count == 0)
        {
            return Fail("Taslak oluşturmak için en az bir öğrenci–ders türü hedefi veya taşınabilir mevcut ders seçiniz.");
        }

        var proposal = await _orchestrator.GenerateProposalAsync(
            teacherId,
            new AutoScheduleGenerateRequest(
                WeekStartDate: input.WeekStartDate,
                SelectedStudentSubjectIds: selectedIds,
                MovableLessonIds: movableIds,
                SlotStepMinutes: Math.Clamp(input.SlotStepMinutes, 15, 60),
                VariantIndex: 0),
            cancellationToken);

        var unscheduledItems = proposal.SolveResult.UnscheduledTasks
            .Select(u => new DraftUnscheduledItemViewModel
            {
                StudentSubjectId = u.Task.StudentSubjectId,
                StudentFullName = u.Task.StudentFullName,
                SubjectName = u.Task.SubjectName,
                DurationMinutes = u.Task.DurationMinutes,
                Reason = u.Reason
            })
            .ToList();

        var existingById = proposal.Context.ExistingLessons.ToDictionary(e => e.LessonId);

        var draft = new ScheduleDraft
        {
            TeacherId = teacherId,
            WeekStartDate = proposal.WeekStartDate,
            Status = proposal.SolveResult.Validation.IsValid
                ? ScheduleDraftStatus.Validated
                : ScheduleDraftStatus.Draft,
            Version = 1,
            VariantIndex = 0,
            SlotStepMinutes = Math.Clamp(input.SlotStepMinutes, 15, 60),
            InputFingerprint = proposal.InputFingerprint,
            SoftScore = proposal.SolveResult.SoftScore.TotalScore,
            TotalIdleGapMinutes = proposal.SolveResult.SoftScore.TotalIdleGapMinutes,
            SelectedStudentSubjectIdsCsv = string.Join(",", selectedIds),
            MovableLessonIdsCsv = string.Join(",", movableIds),
            UnscheduledSummaryJson = unscheduledItems.Count > 0
                ? JsonSerializer.Serialize(unscheduledItems)
                : null
        };

        foreach (var slot in proposal.SolveResult.ProposedSlots)
        {
            var startUtc = ConvertLocalToUtc(slot.Date, slot.StartLocalTime);
            var endUtc = ConvertLocalToUtc(slot.Date, slot.EndLocalTime);

            DateTime? origStartUtc = null;
            DateTime? origEndUtc = null;
            ScheduleDraftLessonAction action;

            if (slot.IsFixed)
            {
                action = ScheduleDraftLessonAction.KeepFixed;
                origStartUtc = startUtc;
                origEndUtc = endUtc;
            }
            else if (slot.ExistingLessonId.HasValue && existingById.TryGetValue(slot.ExistingLessonId.Value, out var orig))
            {
                action = ScheduleDraftLessonAction.Move;
                origStartUtc = ConvertLocalToUtc(orig.Date, orig.StartLocalTime);
                origEndUtc = ConvertLocalToUtc(orig.Date, orig.EndLocalTime);
            }
            else
            {
                action = ScheduleDraftLessonAction.New;
            }

            draft.Lessons.Add(new ScheduleDraftLesson
            {
                Draft = draft,
                ExistingLessonId = slot.ExistingLessonId,
                StudentSubjectId = slot.StudentSubjectId,
                StartUtc = startUtc,
                EndUtc = endUtc,
                OriginalStartUtc = origStartUtc,
                OriginalEndUtc = origEndUtc,
                Action = action,
                ValidationStatus = "Valid"
            });
        }

        _dbContext.ScheduleDrafts.Add(draft);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var message = unscheduledItems.Count == 0
            ? $"Program taslağı (#{draft.Id}) oluşturuldu ({proposal.NewLessons.Count} yeni, {proposal.MovedLessons.Count(m => m.TimeChanged)} taşınan ders). Canlı takviminiz henüz değişmedi."
            : $"Kısmi program taslağı (#{draft.Id}) oluşturuldu ({unscheduledItems.Count} ders yerleştirilemedi — gerekçeleri aşağıda listelendi). Canlı takviminiz henüz değişmedi.";

        return new ScheduleDraftOperationResult(true, draft.Id, message, Array.Empty<string>());
    }

    public async Task<ScheduleDraftPreviewViewModel?> GetDraftPreviewAsync(
        string teacherId,
        int draftId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Taslak önizlemesi için öğretmen oturumu gereklidir.");
        }

        var draft = await _dbContext.ScheduleDrafts
            .AsNoTracking()
            .Include(d => d.Lessons)
            .ThenInclude(dl => dl.StudentSubject)
            .ThenInclude(ss => ss!.Student)
            .Include(d => d.Lessons)
            .ThenInclude(dl => dl.StudentSubject)
            .ThenInclude(ss => ss!.Subject)
            .FirstOrDefaultAsync(d => d.Id == draftId && d.TeacherId == teacherId, cancellationToken);

        if (draft is null)
        {
            return null;
        }

        var previewItems = draft.Lessons
            .Select(dl =>
            {
                var (date, startLocal, endLocal) = ConvertUtcRangeToLocal(dl.StartUtc, dl.EndUtc);

                DateOnly? origDate = null;
                TimeOnly? origStart = null;
                TimeOnly? origEnd = null;
                if (dl.OriginalStartUtc.HasValue && dl.OriginalEndUtc.HasValue)
                {
                    var origLocal = ConvertUtcRangeToLocal(dl.OriginalStartUtc.Value, dl.OriginalEndUtc.Value);
                    origDate = origLocal.Date;
                    origStart = origLocal.Start;
                    origEnd = origLocal.End;
                }

                return new DraftLessonPreviewItemViewModel
                {
                    DraftLessonId = dl.Id,
                    ExistingLessonId = dl.ExistingLessonId,
                    StudentSubjectId = dl.StudentSubjectId,
                    StudentFullName = dl.StudentSubject?.Student?.FullName ?? $"Öğrenci #{dl.StudentSubjectId}",
                    SubjectName = dl.StudentSubject?.Subject?.Name ?? "Ders",
                    Date = date,
                    StartLocalTime = startLocal,
                    EndLocalTime = endLocal,
                    OriginalDate = origDate,
                    OriginalStartLocalTime = origStart,
                    OriginalEndLocalTime = origEnd,
                    Action = dl.Action,
                    ValidationStatus = dl.ValidationStatus
                };
            })
            .OrderBy(i => i.Date)
            .ThenBy(i => i.StartLocalTime)
            .ThenBy(i => i.DraftLessonId)
            .ToList();

        var days = new List<DraftDayColumnViewModel>(7);
        for (var offset = 0; offset < 7; offset++)
        {
            var date = draft.WeekStartDate.AddDays(offset);
            days.Add(new DraftDayColumnViewModel
            {
                Date = date,
                DayName = TeacherAvailabilityService.GetTurkishDayName(date.DayOfWeek),
                Lessons = previewItems.Where(i => i.Date == date).ToList()
            });
        }

        var unscheduled = DeserializeUnscheduled(draft.UnscheduledSummaryJson);

        return new ScheduleDraftPreviewViewModel
        {
            DraftId = draft.Id,
            WeekStartDate = draft.WeekStartDate,
            Status = draft.Status,
            Version = draft.Version,
            VariantIndex = draft.VariantIndex,
            SoftScore = draft.SoftScore,
            TotalIdleGapMinutes = draft.TotalIdleGapMinutes,
            CreatedAtLocal = ConvertUtcToLocalDateTime(draft.CreatedAtUtc),
            ApprovedAtLocal = draft.ApprovedAtUtc.HasValue ? ConvertUtcToLocalDateTime(draft.ApprovedAtUtc.Value) : null,
            FixedCount = previewItems.Count(i => i.Action == ScheduleDraftLessonAction.KeepFixed),
            MovedCount = previewItems.Count(i => i.Action == ScheduleDraftLessonAction.Move && i.TimeChanged),
            NewCount = previewItems.Count(i => i.Action == ScheduleDraftLessonAction.New),
            Days = days,
            UnscheduledItems = unscheduled
        };
    }

    public async Task<IReadOnlyList<ScheduleDraftSummaryItemViewModel>> GetRecentDraftsAsync(
        string teacherId,
        DateOnly? weekStartDate = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            throw new UnauthorizedAccessException("Taslak listesi için öğretmen oturumu gereklidir.");
        }

        var query = _dbContext.ScheduleDrafts
            .AsNoTracking()
            .Include(d => d.Lessons)
            .Where(d => d.TeacherId == teacherId);

        if (weekStartDate.HasValue)
        {
            var normalized = AutoScheduleOrchestrator.NormalizeToMonday(weekStartDate.Value);
            query = query.Where(d => d.WeekStartDate == normalized);
        }

        var drafts = await query
            .OrderByDescending(d => d.CreatedAtUtc)
            .ThenByDescending(d => d.Id)
            .Take(10)
            .ToListAsync(cancellationToken);

        return drafts.Select(d =>
        {
            var unscheduledCount = DeserializeUnscheduled(d.UnscheduledSummaryJson).Count;
            return new ScheduleDraftSummaryItemViewModel
            {
                DraftId = d.Id,
                WeekStartDate = d.WeekStartDate,
                Status = d.Status,
                Version = d.Version,
                VariantIndex = d.VariantIndex,
                TotalLessonsCount = d.Lessons.Count,
                NewLessonsCount = d.Lessons.Count(l => l.Action == ScheduleDraftLessonAction.New),
                MovedLessonsCount = d.Lessons.Count(l => l.Action == ScheduleDraftLessonAction.Move && l.StartUtc != l.OriginalStartUtc),
                UnscheduledCount = unscheduledCount,
                CreatedAtLocal = ConvertUtcToLocalDateTime(d.CreatedAtUtc)
            };
        }).ToList();
    }

    public async Task<ScheduleDraftOperationResult> DiscardDraftAsync(
        string teacherId,
        int draftId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Fail("Öğretmen kimliği doğrulanamadı.");
        }

        var draft = await _dbContext.ScheduleDrafts
            .FirstOrDefaultAsync(d => d.Id == draftId && d.TeacherId == teacherId, cancellationToken);

        if (draft is null)
        {
            return Fail("Reddedilmek istenen taslak bulunamadı veya hesabınıza ait değil.");
        }

        if (draft.Status == ScheduleDraftStatus.Approved)
        {
            return Fail("Onaylanmış bir program taslağı reddedilemez.");
        }

        draft.Status = ScheduleDraftStatus.Discarded;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new ScheduleDraftOperationResult(
            true,
            draft.Id,
            $"Program taslağı (#{draft.Id}) reddedildi. Canlı ders programınız etkilenmedi.",
            Array.Empty<string>());
    }

    private DateTime ConvertLocalToUtc(DateOnly date, TimeOnly localTime)
    {
        var unspecified = date.ToDateTime(localTime, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, _timeZone);
    }

    private (DateOnly Date, TimeOnly Start, TimeOnly End) ConvertUtcRangeToLocal(DateTime startUtc, DateTime endUtc)
    {
        var sLocal = ConvertUtcToLocalDateTime(startUtc);
        var eLocal = ConvertUtcToLocalDateTime(endUtc);
        return (DateOnly.FromDateTime(sLocal), TimeOnly.FromDateTime(sLocal), TimeOnly.FromDateTime(eLocal));
    }

    private DateTime ConvertUtcToLocalDateTime(DateTime utc)
    {
        var specified = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(specified, _timeZone);
    }

    private static IReadOnlyList<DraftUnscheduledItemViewModel> DeserializeUnscheduled(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<DraftUnscheduledItemViewModel>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<DraftUnscheduledItemViewModel>>(json)
                ?? new List<DraftUnscheduledItemViewModel>();
        }
        catch (JsonException)
        {
            return Array.Empty<DraftUnscheduledItemViewModel>();
        }
    }

    private static ScheduleDraftOperationResult Fail(string error) =>
        new(false, null, null, new[] { error });

    private static TimeZoneInfo ResolveTurkeyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

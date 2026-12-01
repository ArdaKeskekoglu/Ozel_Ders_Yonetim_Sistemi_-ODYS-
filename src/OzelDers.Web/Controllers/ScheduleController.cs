using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.Web.Controllers;

[Authorize]
public class ScheduleController : Controller
{
    private readonly IScheduleService _scheduleService;
    private readonly IPaymentService _paymentService;
    private readonly ICurrentTeacherService _currentTeacherService;

    public ScheduleController(
        IScheduleService scheduleService,
        IPaymentService paymentService,
        ICurrentTeacherService currentTeacherService)
    {
        _scheduleService = scheduleService;
        _paymentService = paymentService;
        _currentTeacherService = currentTeacherService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetWeeklyScheduleAsync(
            teacherId,
            date,
            cancellationToken);

        return View(viewModel);
    }

    [HttpGet]
    public async Task<IActionResult> Details(
        int id,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetLessonDetailsAsync(
            teacherId,
            id,
            cancellationToken);

        if (viewModel is null)
        {
            return NotFound();
        }

        return View(viewModel);
    }

    [HttpGet]
    public async Task<IActionResult> Create(
        DateOnly? date = null,
        int? studentId = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.PrepareCreateLessonViewModelAsync(
            teacherId,
            date,
            studentId,
            existingModel: null,
            cancellationToken);

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        CreateLessonViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();

        if (!ModelState.IsValid)
        {
            var populated = await _scheduleService.PrepareCreateLessonViewModelAsync(
                teacherId,
                model.LessonDate,
                model.PreselectedStudentId,
                model,
                cancellationToken);

            return View(populated);
        }

        var result = await _scheduleService.CreateLessonAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            var populated = await _scheduleService.PrepareCreateLessonViewModelAsync(
                teacherId,
                model.LessonDate,
                model.PreselectedStudentId,
                model,
                cancellationToken);

            return View(populated);
        }

        TempData["SuccessMessage"] = result.InfoMessage ?? "Ders oturumu takvime başarıyla eklendi.";
        return RedirectToAction(nameof(Index), new { date = model.LessonDate.ToString("yyyy-MM-dd") });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(
        int id,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetLessonForEditAsync(
            teacherId,
            id,
            existingModel: null,
            cancellationToken);

        if (viewModel is null)
        {
            return NotFound();
        }

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id,
        EditLessonViewModel model,
        CancellationToken cancellationToken = default)
    {
        model.Id = id;
        var teacherId = _currentTeacherService.GetRequiredTeacherId();

        if (!ModelState.IsValid)
        {
            var populated = await _scheduleService.GetLessonForEditAsync(
                teacherId,
                id,
                model,
                cancellationToken);

            if (populated is null)
            {
                return NotFound();
            }

            return View(populated);
        }

        var result = await _scheduleService.UpdateLessonAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            var populated = await _scheduleService.GetLessonForEditAsync(
                teacherId,
                id,
                model,
                cancellationToken);

            if (populated is null)
            {
                return NotFound();
            }

            return View(populated);
        }

        TempData["SuccessMessage"] = result.InfoMessage ?? "Ders oturumu başarıyla güncellendi.";
        return RedirectToAction(nameof(Index), new { date = model.LessonDate.ToString("yyyy-MM-dd") });
    }

    [HttpGet]
    public async Task<IActionResult> Reschedule(
        int id,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetLessonForRescheduleAsync(
            teacherId,
            id,
            cancellationToken);

        if (viewModel is null)
        {
            return NotFound();
        }

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reschedule(
        int id,
        RescheduleLessonViewModel model,
        CancellationToken cancellationToken = default)
    {
        model.LessonId = id;
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.RescheduleLessonAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            return View(model);
        }

        TempData["SuccessMessage"] = result.InfoMessage ?? "Ders oturumu ertelendi.";
        return RedirectToAction(nameof(Index), new { date = model.NewDate.ToString("yyyy-MM-dd") });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(
        int id,
        string? cancelReason = null,
        DateOnly? returnDate = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.CancelLessonAsync(
            teacherId,
            id,
            cancelReason,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Ders oturumu iptal edilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        return RedirectToAction(
            nameof(Index),
            returnDate.HasValue ? new { date = returnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(
        int id,
        DateOnly? returnDate = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.RestoreCancelledLessonAsync(
            teacherId,
            id,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "İptal edilen ders yeniden aktifleştirilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        return RedirectToAction(
            nameof(Index),
            returnDate.HasValue ? new { date = returnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(
        int id,
        DateOnly? returnDate = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.DeleteLessonAsync(
            teacherId,
            id,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Ders kaydı kaldırılamadı.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        return RedirectToAction(
            nameof(Index),
            returnDate.HasValue ? new { date = returnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpGet]
    public async Task<IActionResult> PendingAttendance(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetPendingAttendanceLessonsAsync(
            teacherId,
            date,
            cancellationToken);

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordAttendance(
        RecordLessonAttendanceInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.RecordAttendanceAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Yoklama durumu kaydedilemedi.";
        }
        else
        {
            var infoMessage = result.InfoMessage;

            if (model.MarkFullPaymentReceived)
            {
                var paymentResult = await _paymentService.RecordFullLessonPaymentAsync(
                    teacherId,
                    new RecordFullLessonPaymentInputViewModel
                    {
                        LessonId = model.LessonId,
                        Method = model.PaymentMethod,
                        Note = model.AttendanceNote
                    },
                    cancellationToken);

                if (paymentResult.Succeeded)
                {
                    infoMessage = $"{infoMessage} {paymentResult.InfoMessage}";
                }
                else
                {
                    TempData["ErrorMessage"] = paymentResult.Errors.FirstOrDefault();
                }
            }

            TempData["SuccessMessage"] = infoMessage;
        }

        if (model.ReturnToLessonHistory)
        {
            return RedirectToAction(nameof(LessonHistory));
        }

        if (model.ReturnToPendingCenter)
        {
            return RedirectToAction(
                nameof(PendingAttendance),
                model.ReturnDate.HasValue ? new { date = model.ReturnDate.Value.ToString("yyyy-MM-dd") } : null);
        }

        if (model.ReturnToDetails)
        {
            return RedirectToAction(nameof(Details), new { id = model.LessonId });
        }

        return RedirectToAction(
            nameof(Index),
            model.ReturnDate.HasValue ? new { date = model.ReturnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BatchRecordAttendance(
        BatchRecordAttendanceInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.BatchRecordAttendanceAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Toplu yoklama kaydedilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        return RedirectToAction(
            nameof(PendingAttendance),
            model.FilterDate.HasValue ? new { date = model.FilterDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetFeeDecision(
        SetLessonFeeDecisionInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _scheduleService.SetLessonFeeDecisionAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Ücret kararı kaydedilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        if (model.ReturnToLessonHistory)
        {
            return RedirectToAction(nameof(LessonHistory));
        }

        if (model.ReturnToPendingCenter)
        {
            return RedirectToAction(
                nameof(PendingAttendance),
                model.ReturnDate.HasValue ? new { date = model.ReturnDate.Value.ToString("yyyy-MM-dd") } : null);
        }

        if (model.ReturnToDetails)
        {
            return RedirectToAction(nameof(Details), new { id = model.LessonId });
        }

        return RedirectToAction(
            nameof(Index),
            model.ReturnDate.HasValue ? new { date = model.ReturnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordFullPayment(
        RecordFullLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _paymentService.RecordFullLessonPaymentAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Tam ödeme kaydedilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        if (model.ReturnToDetails)
        {
            return RedirectToAction(nameof(Details), new { id = model.LessonId });
        }

        return RedirectToAction(
            nameof(Index),
            model.ReturnDate.HasValue ? new { date = model.ReturnDate.Value.ToString("yyyy-MM-dd") } : null);
    }

    [HttpGet]
    public async Task<IActionResult> StudentBatchPayment(
        int studentId,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _paymentService.PrepareStudentBatchPaymentViewModelAsync(
            teacherId,
            studentId,
            existingModel: null,
            cancellationToken);

        if (viewModel is null)
        {
            return NotFound();
        }

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StudentBatchPayment(
        StudentBatchPaymentViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _paymentService.RecordStudentBatchPaymentAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error);
            }

            var populated = await _paymentService.PrepareStudentBatchPaymentViewModelAsync(
                teacherId,
                model.StudentId,
                model,
                cancellationToken);

            if (populated is null)
            {
                return NotFound();
            }

            return View(populated);
        }

        TempData["SuccessMessage"] = result.InfoMessage;
        return RedirectToAction("Details", "Students", new { id = model.StudentId });
    }

    [HttpGet]
    public async Task<IActionResult> Receivables(
        string? searchTerm = null,
        bool onlyWithOpenBalance = false,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _paymentService.GetTeacherReceivablesSummaryAsync(
            teacherId,
            searchTerm,
            onlyWithOpenBalance,
            cancellationToken);

        return View(viewModel);
    }

    [HttpGet]
    public async Task<IActionResult> PaymentHistory(
        int? studentId = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        PaymentMethod? method = null,
        bool includeVoided = true,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _paymentService.GetPaymentHistoryAsync(
            teacherId,
            studentId,
            startDate,
            endDate,
            method,
            includeVoided,
            cancellationToken);

        return View(viewModel);
    }

    [HttpGet]
    public async Task<IActionResult> PaymentDetails(
        int id,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _paymentService.GetPaymentDetailsAsync(
            teacherId,
            id,
            cancellationToken);

        if (viewModel is null)
        {
            return NotFound();
        }

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VoidPayment(
        VoidPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _paymentService.VoidPaymentAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Ödeme kaydı iptal edilemedi.";
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }

        return RedirectToAction(nameof(PaymentDetails), new { id = model.PaymentId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CorrectPayment(
        CorrectPaymentInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _paymentService.CorrectPaymentAsync(
            teacherId,
            model,
            cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Ödeme kaydı düzeltilemedi.";
            return RedirectToAction(nameof(PaymentDetails), new { id = model.PaymentId });
        }

        TempData["SuccessMessage"] = result.InfoMessage;
        return RedirectToAction(nameof(PaymentDetails), new { id = result.Payment?.Id ?? model.PaymentId });
    }

    [HttpGet]
    public async Task<IActionResult> LessonHistory(
        int? studentId = null,
        int? subjectId = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        LessonHistoryStatusFilter statusFilter = LessonHistoryStatusFilter.All,
        LessonPaymentStatus? paymentStatusFilter = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var viewModel = await _scheduleService.GetLessonHistoryAsync(
            teacherId,
            studentId,
            subjectId,
            startDate,
            endDate,
            statusFilter,
            paymentStatusFilter,
            cancellationToken);

        return View(viewModel);
    }
}

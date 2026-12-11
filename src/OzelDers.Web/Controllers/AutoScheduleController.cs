using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.AutoSchedule;

namespace OzelDers.Web.Controllers;

/// <summary>
/// Tek haftalık otomatik program oluşturma, taslak önizleme ve reddetme ekranları (FR-083..FR-101, Faz 37).
/// </summary>
[Authorize]
public class AutoScheduleController : Controller
{
    private readonly IAutoScheduleOrchestrator _orchestrator;
    private readonly IScheduleDraftService _draftService;
    private readonly ICurrentTeacherService _currentTeacherService;

    public AutoScheduleController(
        IAutoScheduleOrchestrator orchestrator,
        IScheduleDraftService draftService,
        ICurrentTeacherService currentTeacherService)
    {
        _orchestrator = orchestrator;
        _draftService = draftService;
        _currentTeacherService = currentTeacherService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var refDate = date ?? DateOnly.FromDateTime(DateTime.Today);

        var setup = await _orchestrator.PrepareWeekSetupAsync(teacherId, refDate, cancellationToken);
        var recentDrafts = await _draftService.GetRecentDraftsAsync(teacherId, setup.WeekStartDate, cancellationToken);

        return View(new AutoScheduleIndexPageViewModel
        {
            Setup = setup,
            RecentDrafts = recentDrafts
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateDraft(
        GenerateScheduleDraftInputViewModel input,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _draftService.GenerateAndSaveDraftAsync(teacherId, input, cancellationToken);

        if (!result.Succeeded || !result.DraftId.HasValue)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Program taslağı oluşturulamadı.";
            return RedirectToAction(nameof(Index), new { date = input.WeekStartDate.ToString("yyyy-MM-dd") });
        }

        TempData["SuccessMessage"] = result.InfoMessage;
        return RedirectToAction(nameof(Preview), new { id = result.DraftId.Value });
    }

    [HttpGet]
    public async Task<IActionResult> Preview(
        int id,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var model = await _draftService.GetDraftPreviewAsync(teacherId, id, cancellationToken);

        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Discard(
        int draftId,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _draftService.DiscardDraftAsync(teacherId, draftId, cancellationToken);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? "Taslak reddedilemedi.";
            return RedirectToAction(nameof(Preview), new { id = draftId });
        }

        TempData["SuccessMessage"] = result.InfoMessage;
        return RedirectToAction(nameof(Index));
    }
}

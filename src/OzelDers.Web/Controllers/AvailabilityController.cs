using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OzelDers.Web.Services.Abstractions;
using OzelDers.Web.ViewModels.Availability;

namespace OzelDers.Web.Controllers;

/// <summary>
/// Öğretmenin haftalık çalışma gün/saatlerini, mola/günlük maksimum ders yükünü ve
/// tarihe özel istisnalarını yönettiği controller (FR-048..FR-052, Faz 32).
/// </summary>
[Authorize]
public class AvailabilityController : Controller
{
    private readonly ITeacherAvailabilityService _availabilityService;
    private readonly ICurrentTeacherService _currentTeacherService;

    public AvailabilityController(
        ITeacherAvailabilityService availabilityService,
        ICurrentTeacherService currentTeacherService)
    {
        _availabilityService = availabilityService;
        _currentTeacherService = currentTeacherService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var model = await _availabilityService.GetAvailabilityPageAsync(teacherId, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddWeeklySlot(
        AddTeacherAvailabilitySlotInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = GetFirstModelStateError() ?? "Geçersiz çalışma aralığı girildi.";
            return RedirectToAction(nameof(Index));
        }

        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.AddWeeklySlotAsync(teacherId, model, cancellationToken);

        SetTempDataMessage(result, "Çalışma aralığı eklenemedi.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteWeeklySlot(
        int slotId,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.DeleteWeeklySlotAsync(teacherId, slotId, cancellationToken);

        SetTempDataMessage(result, "Çalışma aralığı silinemedi.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearDaySlots(
        DayOfWeek dayOfWeek,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.ClearDaySlotsAsync(teacherId, dayOfWeek, cancellationToken);

        SetTempDataMessage(result, "Gün çalışılmayan gün olarak işaretlenemedi.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSettings(
        UpdateTeacherSettingsInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = GetFirstModelStateError() ?? "Geçersiz çalışma/mola ayarı girildi.";
            return RedirectToAction(nameof(Index));
        }

        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.UpdateSettingsAsync(teacherId, model, cancellationToken);

        SetTempDataMessage(result, "Ayarlar kaydedilemedi.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddException(
        AddTeacherAvailabilityExceptionInputViewModel model,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = GetFirstModelStateError() ?? "Geçersiz istisna bilgisi girildi.";
            return RedirectToAction(nameof(Index));
        }

        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.AddExceptionAsync(teacherId, model, cancellationToken);

        SetTempDataMessage(result, "İstisna kaydı eklenemedi.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteException(
        int exceptionId,
        CancellationToken cancellationToken = default)
    {
        var teacherId = _currentTeacherService.GetRequiredTeacherId();
        var result = await _availabilityService.DeleteExceptionAsync(teacherId, exceptionId, cancellationToken);

        SetTempDataMessage(result, "İstisna kaydı silinemedi.");
        return RedirectToAction(nameof(Index));
    }

    private void SetTempDataMessage(AvailabilityOperationResult result, string fallbackError)
    {
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = result.Errors.FirstOrDefault() ?? fallbackError;
        }
        else
        {
            TempData["SuccessMessage"] = result.InfoMessage;
        }
    }

    private string? GetFirstModelStateError() =>
        ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
}

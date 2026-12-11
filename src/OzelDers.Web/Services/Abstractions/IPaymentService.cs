using OzelDers.Web.Domain.Entities;
using OzelDers.Web.Domain.Enums;
using OzelDers.Web.ViewModels.Schedule;

namespace OzelDers.Web.Services.Abstractions;

public sealed record PaymentOperationResult(
    bool Succeeded,
    Payment? Payment,
    string? InfoMessage,
    IReadOnlyList<string> Errors);

/// <summary>
/// Öğretmenin ders ücret tahakkuklarına (LessonCharges) karşı tam ödeme (tahsilat) kaydetmesini,
/// ödeme doğrulamasını ve tahakkuk-tahsilat dağılım bütünlüğünü yürüten servis sözleşmesi
/// (FR-008, FR-071, FR-072, FR-075, FR-082, BR-06..BR-08).
/// </summary>
public interface IPaymentService
{
    /// <summary>
    /// Belirtilen ders oturumunun aktif tahakkuku (LessonCharge) için kalan açık borcun tamamını
    /// (veya model.Amount belirtilmişse kısmi tutarını) tahsil ederek Payment ve PaymentAllocation kaydı oluşturur
    /// (FR-071, FR-073, BR-06, BR-07).
    /// </summary>
    Task<PaymentOperationResult> RecordFullLessonPaymentAsync(
        string teacherId,
        RecordFullLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Belirtilen ders oturumu için kısmi veya tam ödeme (0 &lt; Amount &lt;= RemainingBalance) kaydeder (FR-071, FR-073, BR-07).
    /// </summary>
    Task<PaymentOperationResult> RecordLessonPaymentAsync(
        string teacherId,
        RecordLessonPaymentInputViewModel model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğrencinin kalan açık borcu bulunan tüm ders tahakkuklarını kronolojik sırayla getirerek
    /// kısmi/toplu tahsilat ekran modelini hazırlar (FR-073, FR-074, DEC-03).
    /// </summary>
    Task<StudentBatchPaymentViewModel?> PrepareStudentBatchPaymentViewModelAsync(
        string teacherId,
        int studentId,
        StudentBatchPaymentViewModel? existingModel = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğrencinin bir veya birden fazla açık ders tahakkukuna kısmi veya toplu tahsilat kaydeder;
    /// toplam dağıtım tutarının ödeme tutarıyla eşleştiğini ve hiçbir tahakkukun kalan borcunun aşılmadığını doğrular
    /// (FR-073, FR-074, BR-06, BR-07, DEC-03).
    /// </summary>
    Task<PaymentOperationResult> RecordStudentBatchPaymentAsync(
        string teacherId,
        StudentBatchPaymentViewModel model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğretmenin tüm öğrencilerinden toplam tahakkuk, toplam tahsilat ve toplam kalan alacağını
    /// ve öğrenci bazında bakiye hesaplarını (Tahakkuk - Tahsilat = Kalan) getirir (FR-075, FR-078, FR-079, FR-135).
    /// </summary>
    Task<TeacherReceivablesSummaryViewModel> GetTeacherReceivablesSummaryAsync(
        string teacherId,
        string? searchTerm = null,
        bool onlyWithOpenBalance = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Öğretmenin tahsilat geçmişini tarih aralığı, öğrenci, ödeme yöntemi ve iptal durumuna göre filtreleyerek,
    /// 3 genel finansal kart toplamı, satır bazlı tarihsel bakiyeler, sayfalama ve denetim izi kayıtlarıyla getirir
    /// (FR-076..FR-079, FR-081, C1).
    /// </summary>
    Task<PaymentHistoryViewModel> GetPaymentHistoryAsync(
        string teacherId,
        int? studentId = null,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        PaymentMethod? method = null,
        bool includeVoided = true,
        int page = 1,
        int pageSize = 15,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Tek bir tahsilat kaydının detaylarını, dağıtıldığı dersleri, maksimum düzeltilebilir tutarı ve
    /// denetim geçmişini (AuditLogs) getirir (FR-080, FR-081, BR-09).
    /// </summary>
    Task<PaymentDetailsViewModel?> GetPaymentDetailsAsync(
        string teacherId,
        int paymentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ödeme Düzelt modalı için öğrencinin toplam tahakkukunu, diğer aktif ödemelerini, mevcut borcunu,
    /// maksimum güvenli düzeltme tutarını ve sonraki aktif ödeme sayısını önizleme olarak döner (Aşama C3).
    /// </summary>
    Task<PaymentCorrectionPreviewViewModel?> GetPaymentCorrectionPreviewAsync(
        string teacherId,
        int paymentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hatalı bir tahsilatı fiziksel olarak silmeden gerekçesiyle iptal (Void) eder, bağlı ders borçlarını
    /// geri açar ve AuditLogs tablosuna denetim kaydı ekler (FR-080, FR-081, BR-09).
    /// </summary>
    Task<PaymentOperationResult> VoidPaymentAsync(
        string teacherId,
        VoidPaymentInputViewModel model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hatalı bir tahsilatı kontrollü şekilde düzeltir: yalnızca yöntem/not değişmişse mevcut kaydı günceller,
    /// tutar değişmişse eski ödemeyi gerekçeli biçimde iptal edip yeni tutarı aynı ders tahakkuklarına (BR-07 sınırları içinde)
    /// yeniden dağıtır ve her durumda AuditLogs denetim kaydı oluşturur (FR-080, FR-081, BR-07, BR-09).
    /// </summary>
    Task<PaymentOperationResult> CorrectPaymentAsync(
        string teacherId,
        CorrectPaymentInputViewModel model,
        CancellationToken cancellationToken = default);
}

namespace OzelDers.Web.Domain.Enums;

/// <summary>
/// Öğrenciden alınan ödemenin (tahsilatın) ödeme yöntemi (FR-071).
/// </summary>
public enum PaymentMethod
{
    /// <summary>
    /// Nakit ödeme.
    /// </summary>
    Cash = 0,

    /// <summary>
    /// Banka havalesi / EFT / FAST.
    /// </summary>
    BankTransfer = 1,

    /// <summary>
    /// Banka veya kredi kartı.
    /// </summary>
    Card = 2,

    /// <summary>
    /// Diğer ödeme yöntemleri.
    /// </summary>
    Other = 3
}

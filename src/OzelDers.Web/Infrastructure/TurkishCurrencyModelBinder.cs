using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace OzelDers.Web.Infrastructure;

/// <summary>
/// Yalnızca finansal para tutarı alanları için deterministik Türkçe / ondalık ayrıştırıcı.
/// Açık format kuralları:
/// - "1400", "600" -> 1400, 600
/// - "1400,50", "0,50" -> 1400.50, 0.50 (tek virgül + 1–2 ondalık hane)
/// - "1.400,00", "1.250.000,75" -> 1400.00, 1250000.75 (3'lü nokta binlik grubu + virgül ondalık)
/// - "1400.00", "1400.50" -> 1400.00, 1400.50 (tek nokta + 1–2 ondalık hane; asla 100 katına çıkmaz)
/// - "1.400", "12.500" -> 1400, 12500 (1–3 haneli sıfır dışı tam kısım + tam 3 haneli binlik grubu)
/// - Belirsiz veya hatalı girişler (örn. "1.40,00", "1,400.00", "1400.123", "1400,123", "-50", "abc") güvenli biçimde reddedilir.
/// </summary>
public static class TurkishCurrencyParser
{
    public static bool TryParse(string? rawInput, out decimal value, out string? errorMessage)
    {
        value = 0m;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            errorMessage = "Lütfen geçerli bir tutar giriniz.";
            return false;
        }

        var normalized = rawInput.Trim();

        // İsteğe bağlı baştaki veya sondaki para birimi simgesini temizle (₺ veya TL)
        if (normalized.EndsWith("₺", StringComparison.Ordinal))
        {
            normalized = normalized[..^1].Trim();
        }
        else if (normalized.StartsWith("₺", StringComparison.Ordinal))
        {
            normalized = normalized[1..].Trim();
        }
        else if (normalized.EndsWith("TL", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^2].Trim();
        }

        if (string.IsNullOrEmpty(normalized))
        {
            errorMessage = "Lütfen geçerli bir tutar giriniz.";
            return false;
        }

        // Yalnızca rakam, nokta ve virgül karakterlerine izin ver (negatif, harf veya boşluk reddedilir)
        foreach (var ch in normalized)
        {
            if (!char.IsAsciiDigit(ch) && ch != '.' && ch != ',')
            {
                errorMessage = "Tutar yalnızca rakam ve geçerli ondalık/binlik ayırıcı içermelidir (örn: 1400, 1400,50 veya 1.400,00).";
                return false;
            }
        }

        if (normalized[0] is '.' or ',' || normalized[^1] is '.' or ',')
        {
            errorMessage = "Geçersiz tutar biçimi. Örnek geçerli girişler: 1400, 1400,50 veya 1.400,00.";
            return false;
        }

        var hasDot = normalized.Contains('.');
        var hasComma = normalized.Contains(',');

        string invariantCandidate;

        if (hasDot && hasComma)
        {
            // Türkçe format: nokta binlik ayırıcı, virgül ondalık ayırıcı olmalıdır; tek virgül ve en sonda yer almalıdır
            var firstComma = normalized.IndexOf(',');
            var lastComma = normalized.LastIndexOf(',');
            var lastDot = normalized.LastIndexOf('.');

            if (firstComma != lastComma || lastDot > firstComma)
            {
                errorMessage = "Belirsiz veya geçersiz tutar biçimi. Örnek: 1.400,00 veya 1400,50.";
                return false;
            }

            var intPart = normalized[..firstComma];
            var fracPart = normalized[(firstComma + 1)..];

            if (!IsValidDotThousandsGroup(intPart) || fracPart.Length is < 1 or > 2)
            {
                errorMessage = "Geçersiz binlik veya kuruş biçimi. Kuruş kısmı en fazla 2 hane olmalıdır (örn: 1.400,50).";
                return false;
            }

            invariantCandidate = $"{intPart.Replace(".", string.Empty)}.{fracPart}";
        }
        else if (hasComma)
        {
            var firstComma = normalized.IndexOf(',');
            var lastComma = normalized.LastIndexOf(',');
            if (firstComma != lastComma)
            {
                errorMessage = "Tutar içinde birden fazla virgül kullanılamaz.";
                return false;
            }

            var intPart = normalized[..firstComma];
            var fracPart = normalized[(firstComma + 1)..];

            if (intPart.Length == 0 || fracPart.Length is < 1 or > 2)
            {
                errorMessage = "Kuruş kısmı 1 veya 2 hane olmalıdır (örn: 1400,50).";
                return false;
            }

            invariantCandidate = $"{intPart}.{fracPart}";
        }
        else if (hasDot)
        {
            var dotParts = normalized.Split('.');
            if (dotParts.Length == 2)
            {
                var intPart = dotParts[0];
                var rightPart = dotParts[1];

                if (rightPart.Length is 1 or 2)
                {
                    // Standart noktalı ondalık giriş (örn. 1400.00 veya 1400.50) -> Asla 100 katına çıkmasın
                    invariantCandidate = $"{intPart}.{rightPart}";
                }
                else if (rightPart.Length == 3 && intPart.Length is >= 1 and <= 3 && !intPart.Equals("0", StringComparison.Ordinal))
                {
                    // Türkçe binlik ayırıcı (örn. 1.400 veya 12.500)
                    invariantCandidate = $"{intPart}{rightPart}";
                }
                else
                {
                    errorMessage = "Belirsiz tutar biçimi. Kuruş için virgül kullanınız (örn: 1.400,50 veya 1400,50).";
                    return false;
                }
            }
            else
            {
                // Birden fazla nokta varsa yalnızca geçerli 3'lü binlik gruplarına izin ver (örn. 1.250.000)
                if (!IsValidDotThousandsGroup(normalized))
                {
                    errorMessage = "Geçersiz binlik ayırıcı kullanımı. Örnek: 1.400,00 veya 1.250.000.";
                    return false;
                }

                invariantCandidate = normalized.Replace(".", string.Empty);
            }
        }
        else
        {
            invariantCandidate = normalized;
        }

        if (!decimal.TryParse(
                invariantCandidate,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed < 0m)
        {
            errorMessage = "Tutar geçerli bir sayı olarak yorumlanamadı.";
            return false;
        }

        value = decimal.Round(parsed, 2);
        return true;
    }

    private static bool IsValidDotThousandsGroup(string integerPart)
    {
        var groups = integerPart.Split('.');
        if (groups.Length < 2)
        {
            return false;
        }

        if (groups[0].Length is < 1 or > 3)
        {
            return false;
        }

        for (var i = 1; i < groups.Length; i++)
        {
            if (groups[i].Length != 3)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Yalnızca [TurkishCurrency] niteliği ile işaretlenmiş finansal para alanlarına uygulanan MVC ModelBinder.
/// Diğer decimal alanlarını etkilemez.
/// </summary>
public sealed class TurkishCurrencyModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var modelName = bindingContext.ModelName;
        var valueProviderResult = bindingContext.ValueProvider.GetValue(modelName);
        if (valueProviderResult == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(modelName, valueProviderResult);
        var rawValue = valueProviderResult.FirstValue;
        var isNullable = Nullable.GetUnderlyingType(bindingContext.ModelType) is not null;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            if (isNullable)
            {
                bindingContext.Result = ModelBindingResult.Success(null);
            }
            else
            {
                bindingContext.ModelState.TryAddModelError(modelName, "Lütfen geçerli bir tutar giriniz.");
            }

            return Task.CompletedTask;
        }

        if (!TurkishCurrencyParser.TryParse(rawValue, out var parsedAmount, out var errorMessage))
        {
            bindingContext.ModelState.TryAddModelError(
                modelName,
                errorMessage ?? "Geçersiz para tutarı biçimi.");
            return Task.CompletedTask;
        }

        bindingContext.Result = ModelBindingResult.Success(parsedAmount);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Finansal para tutarı alanlarını Türkçe para biçimlendirmesiyle (örn. 1.400,00 / 1400,50 / 1400)
/// güvenli biçimde bağlamak için kullanılır.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class TurkishCurrencyAttribute : ModelBinderAttribute
{
    public TurkishCurrencyAttribute()
        : base(typeof(TurkishCurrencyModelBinder))
    {
    }
}

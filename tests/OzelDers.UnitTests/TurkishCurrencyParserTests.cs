using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using OzelDers.Web.Infrastructure;

namespace OzelDers.UnitTests;

public class TurkishCurrencyParserTests
{
    [Theory]
    [InlineData("1400", 1400.00)]
    [InlineData("1400,50", 1400.50)]
    [InlineData("1.400,00", 1400.00)]
    [InlineData("1.400,50", 1400.50)]
    [InlineData("600", 600.00)]
    [InlineData("600,5", 600.50)]
    [InlineData("0,50", 0.50)]
    [InlineData("1400.00", 1400.00)]
    [InlineData("1400.50", 1400.50)]
    [InlineData("1.400", 1400.00)]
    [InlineData("12.500", 12500.00)]
    [InlineData("1.250.000,75", 1250000.75)]
    [InlineData("1.400,00 ₺", 1400.00)]
    [InlineData("1400 TL", 1400.00)]
    public void TryParse_ParsesValidTurkishAndDecimalFormatsWithoutMultiplyingBy100(string rawInput, double expectedDouble)
    {
        var expected = (decimal)expectedDouble;

        var ok = TurkishCurrencyParser.TryParse(rawInput, out var actual, out var error);

        Assert.True(ok, $"Beklenen geçerli giriş reddedildi: '{rawInput}' -> {error}");
        Assert.Null(error);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-1400")]
    [InlineData("+1400")]
    [InlineData("abc")]
    [InlineData("14 00")]
    [InlineData(",50")]
    [InlineData(".50")]
    [InlineData("1400.")]
    [InlineData("1400,")]
    [InlineData("1.40,00")]
    [InlineData("1,400.00")]
    [InlineData("1400,123")]
    [InlineData("1400.123")]
    [InlineData("0.500")]
    [InlineData("1.2.3")]
    [InlineData("1400,,50")]
    public void TryParse_RejectsInvalidOrAmbiguousInputsSafely(string rawInput)
    {
        var ok = TurkishCurrencyParser.TryParse(rawInput, out var actual, out var error);

        Assert.False(ok, $"Geçersiz/belirsiz giriş kabul edilmemeliydi: '{rawInput}' -> {actual}");
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("1.400,00", 1400.00)]
    [InlineData("1400.00", 1400.00)]
    [InlineData("1400,50", 1400.50)]
    [InlineData("600", 600.00)]
    public async Task TurkishCurrencyModelBinder_BindsCorrectlyUnderTurkishCulture_Without100xBug(string submittedValue, double expectedDouble)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var trCulture = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentCulture = trCulture;
            CultureInfo.CurrentUICulture = trCulture;

            var binder = new TurkishCurrencyModelBinder();
            var metadataProvider = new EmptyModelMetadataProvider();
            var context = new DefaultModelBindingContext
            {
                ModelName = "PaymentAmount",
                ModelMetadata = metadataProvider.GetMetadataForType(typeof(decimal)),
                ModelState = new ModelStateDictionary(),
                ValueProvider = new SimpleValueProvider("PaymentAmount", submittedValue)
            };

            await binder.BindModelAsync(context);

            Assert.True(context.Result.IsModelSet);
            Assert.Equal(0, context.ModelState.ErrorCount);
            Assert.Equal((decimal)expectedDouble, Assert.IsType<decimal>(context.Result.Model));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public async Task TurkishCurrencyModelBinder_AddsModelErrorForInvalidInput_AndAllowsEmptyForNullableDecimal()
    {
        var binder = new TurkishCurrencyModelBinder();
        var metadataProvider = new EmptyModelMetadataProvider();

        // 1. Geçersiz giriş -> ModelState hatası eklenmeli
        var invalidContext = new DefaultModelBindingContext
        {
            ModelName = "Amount",
            ModelMetadata = metadataProvider.GetMetadataForType(typeof(decimal?)),
            ModelState = new ModelStateDictionary(),
            ValueProvider = new SimpleValueProvider("Amount", "1,400.00")
        };

        await binder.BindModelAsync(invalidContext);

        Assert.True(invalidContext.ModelState.ErrorCount > 0);
        Assert.False(invalidContext.Result.IsModelSet);

        // 2. Nullable decimal için boş giriş -> null olarak başarılı bağlanmalı
        var emptyNullableContext = new DefaultModelBindingContext
        {
            ModelName = "Amount",
            ModelMetadata = metadataProvider.GetMetadataForType(typeof(decimal?)),
            ModelState = new ModelStateDictionary(),
            ValueProvider = new SimpleValueProvider("Amount", "")
        };

        await binder.BindModelAsync(emptyNullableContext);

        Assert.Equal(0, emptyNullableContext.ModelState.ErrorCount);
        Assert.True(emptyNullableContext.Result.IsModelSet);
        Assert.Null(emptyNullableContext.Result.Model);
    }

    private sealed class SimpleValueProvider : IValueProvider
    {
        private readonly string _key;
        private readonly string _value;

        public SimpleValueProvider(string key, string value)
        {
            _key = key;
            _value = value;
        }

        public bool ContainsPrefix(string prefix) =>
            string.Equals(prefix, _key, StringComparison.OrdinalIgnoreCase);

        public ValueProviderResult GetValue(string key) =>
            string.Equals(key, _key, StringComparison.OrdinalIgnoreCase)
                ? new ValueProviderResult(_value, CultureInfo.GetCultureInfo("tr-TR"))
                : ValueProviderResult.None;
    }
}

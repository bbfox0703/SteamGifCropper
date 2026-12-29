using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GifProcessorApp;
using AppResources = SteamGifCropper.Properties.Resources;

namespace SteamGifCropper.Tests;

public class LocalizationTests
{
    [Theory]
    [InlineData("zh-TW", "zh-TW")]
    [InlineData("zh-HK", "zh-TW")]
    [InlineData("zh-MO", "zh-TW")]
    [InlineData("zh-Hant", "zh-TW")]
    [InlineData("zh-CN", "en")]
    [InlineData("ja-JP", "ja")]
    [InlineData("de-DE", "en")]
    public void SupportedCulture_MatchesRegionalVariants(string display, string expected) =>
        Assert.Equal(expected, Program.SupportedCulture(new CultureInfo(display)).Name);

    [Theory]
    [InlineData("en")]
    [InlineData("zh-TW")]
    [InlineData("ja")]
    public void Strings_ExistInEveryLanguageWithRealLineBreaks(string culture)
    {
        // "en" has no satellite: its strings are the neutral ones.
        var target = culture == "en" ? CultureInfo.InvariantCulture : new CultureInfo(culture);
        var strings = AppResources.ResourceManager.GetResourceSet(target, true, false)!
            .Cast<DictionaryEntry>().Where(e => e.Value is string).ToDictionary(e => (string)e.Key, e => (string)e.Value!);

        Assert.DoesNotContain(strings, s => s.Value.Contains("\\n"));

        var missing = typeof(AppResources).GetProperties(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(p => p.PropertyType == typeof(string) && !strings.ContainsKey(p.Name)).Select(p => p.Name);
        Assert.Empty(missing);
    }
}

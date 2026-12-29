using GifProcessorApp;
using Xunit;

namespace SteamGifCropper.Tests;

public class WindowsThemeManagerTests
{
    private class MockRegistryProvider : IRegistryProvider
    {
        private readonly object? _value;
        public MockRegistryProvider(object? value) => _value = value;
        public object? GetValue(string subKey, string valueName) => _value;
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void IsDarkModeEnabled_ReturnsExpected(int registryValue, bool expected)
    {
        var provider = new MockRegistryProvider(registryValue);
        bool result = WindowsThemeManager.IsDarkModeEnabled(provider);
        Assert.Equal(expected, result);
    }

    private class FakeRegistry : IRegistryProvider
    {
        private readonly System.Func<string, string, object?> _read;
        public FakeRegistry(System.Func<string, string, object?> read) => _read = read;
        public object? GetValue(string subKey, string valueName) => _read(subKey, valueName);
    }

    [Fact]
    public void IsDarkModeEnabled_ReadsTheAppSettingAndDefaultsToLight()
    {
        Assert.True(WindowsThemeManager.IsDarkModeEnabled(new FakeRegistry((key, name) =>
            (key, name) == (@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") ? 0 : 1)));
        Assert.False(WindowsThemeManager.IsDarkModeEnabled(new FakeRegistry((_, _) => null)));
        Assert.False(WindowsThemeManager.IsDarkModeEnabled(new FakeRegistry((_, _) => throw new System.Security.SecurityException())));
    }

    [Fact]
    public void SwitchingTheme_KeepsTextReadable()
    {
        foreach (var control in new System.Windows.Forms.Control[]
        {
            new System.Windows.Forms.RadioButton(), new System.Windows.Forms.ComboBox(), new System.Windows.Forms.ListBox(),
        })
        {
            using var panel = new System.Windows.Forms.Panel();
            panel.Controls.Add(control);
            System.Drawing.Color Background() => control.BackColor.A == 0 ? panel.BackColor : control.BackColor;
            WindowsThemeManager.ApplyThemeToControl(panel, false);
            WindowsThemeManager.ApplyThemeToControl(panel, true);
            Assert.True(control.ForeColor.GetBrightness() - Background().GetBrightness() > 0.5, $"dark {control}");
            WindowsThemeManager.ApplyThemeToControl(panel, false);
            Assert.True(Background().GetBrightness() - control.ForeColor.GetBrightness() > 0.5, $"light {control}");
        }
    }
}

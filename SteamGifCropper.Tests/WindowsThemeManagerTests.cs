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

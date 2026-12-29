using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using GifProcessorApp;
using static SteamGifCropper.Tests.UiDriver;

namespace SteamGifCropper.Tests;

/// <summary>The main form's own behaviour: its settings panel and the language menu.</summary>
public class MainFormTests
{
    private static void Run(Action<UiTestHost.Session> body) => RunSync(ui =>
    {
        Show(ui.Form).SwitchLanguage("en");
        try { body(ui); }
        finally { Program.InitializeLocalization("en"); }
    });

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    [Fact]
    public void GifsiclePanel_IsWhatGifsicleRunsWith()
    {
        Run(ui =>
        {
            Set(ui.Form, ("chkGifsicle", true), ("numUpDownLossy", 45), ("numUpDownPaletteSicle", 100), ("numUpDownOptimize", 2),
                ("numUpDownGifsicleMinKB", 700), ("numUpDownGifsicleTimeout", 90), ("chkAutoFitSplit", true),
                ("numUpDownTargetKB", 4000), ("numUpDownFitAttempts", 9));

            var s = GifProcessor.CaptureGifsicleSnapshot(ui.Form);

            Assert.Equal((true, 45, 100, 2), (s.Enabled, s.Lossy, s.Colors, s.OptimizeLevel));
            Assert.Equal((716_800L, 90), (s.ThresholdBytes, s.TimeoutSeconds));
            Assert.Equal((true, 4_096_000L, 9), (s.AutoFit, s.TargetBytes, s.FitMaxAttempts));

            // Concatenation has its own switch.
            Assert.False(GifProcessor.CaptureGifsicleSnapshot(ui.Form, false, true).Enabled);
        });
    }

    [Theory]
    [InlineData("None", 0)]
    [InlineData("ro64", 1)]
    [InlineData("o8", 2)]
    [InlineData("Default", 3)]
    public void DitherChoice_IsPassedToGifsicle(string caption, int expected)
    {
        Run(ui =>
        {
            var choices = Descendants(ui.Form.groupDither).OfType<RadioButton>().ToList();
            choices.Single(r => r.Text == (caption == "None" ? "ro64" : "None")).PerformClick(); // start elsewhere
            choices.Single(r => r.Text == caption).PerformClick();
            Assert.Equal(expected, GifProcessor.CaptureGifsicleSnapshot(ui.Form).Dither);
        });
    }

    [Fact]
    public void LanguageMenu_TranslatesEveryCaptionAndKeepsTheSettings()
    {
        // The same in every language: the language button itself and two gifsicle option names.
        string[] untranslated = { "btnLanguageChange", "radioBtnDo8", "radioBtnDro64" };
        Run(ui =>
        {
            Dictionary<string, string> Captions() => Descendants(ui.Form)
                .Where(c => c is ButtonBase or Label or GroupBox && c.Text.Length > 0 && !untranslated.Contains(c.Name))
                .ToDictionary(c => c.Name, c => c.Text);
            void Switch(string item) => Get<ToolStripMenuItem>(ui.Form, item).PerformClick();

            Set(ui.Form, ("numUpDownLossy", 45), ("chkGifsicle", true));
            Get<RadioButton>(ui.Form, "radioBtnDo8").PerformClick();
            var english = Captions();
            Assert.True(english.Count > 40);

            Switch("toolStripLangJapanese");
            var japanese = Captions();
            Switch("toolStripLangTradChinese");
            var chinese = Captions();
            Assert.DoesNotContain(english, e => japanese[e.Key] == e.Value || chinese[e.Key] == e.Value);
            Assert.Equal(("水波紋（画像）", "水波紋（圖片）"), (japanese["btnRippleStatic"], chinese["btnRippleStatic"]));

            Switch("toolStripLangEnglish");
            Assert.Equal(english, Captions());
            Assert.Equal((45m, true, 2), (ui.Form.numUpDownLossy.Value, ui.Form.chkGifsicle.Checked, ui.Form.DitherMethod));
        });
    }

    [Theory]
    [InlineData("Ready", "準備完了")]
    [InlineData("Idle.", "待機中")] // what most operations leave behind
    [InlineData("Frame 3 of 10", "Frame 3 of 10")]
    public void SwitchingLanguage_TranslatesARestingStatus(string status, string expected)
    {
        Run(ui =>
        {
            GifProcessor.SetStatusText(ui.Form, status);
            ui.Form.SwitchLanguage("ja");
            Assert.Equal(expected, ui.Form.lblStatus.Text);
            ui.Form.SwitchLanguage("en");
            Assert.Equal(status, ui.Form.lblStatus.Text);
        });
    }
}

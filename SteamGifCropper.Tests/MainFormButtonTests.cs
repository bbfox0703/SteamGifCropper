using System.IO;
using System.Linq;
using System.Windows.Forms;
using GifProcessorApp;
using static SteamGifCropper.Tests.UiDriver;

namespace SteamGifCropper.Tests;

/// <summary>From a click on the main form, through the dialog, to the result.</summary>
public class MainFormButtonTests
{
    // GifMode: null for the dialogs that do not differ between a still image and a GIF.
    private static readonly (string Button, string Caption, string Dialog, bool? GifMode)[] DialogButtons =
    {
        ("btnMergeAndSplit", "Merge 5 GIF files", "MergeFiveGifsDialog", null),
        ("btnMerge2to5GifToOne", "Merge 2-5 GIF files", "MergeGifsDialog", null),
        ("btnConcatenateGifs", "Concatenate GIFs", "ConcatenateGifsDialog", null),
        ("btnOverlayGIF", "Overlay GIF over GIF", "OverlayGifDialog", null),
        ("btnScrollStaticImage", "Scroll image/GIF", "ScrollStaticImageDialog", null),
        ("btnScrollAnimatedGif", "Scroll animated GIF", "ScrollStaticImageDialog", null),
        ("btnGridMosaic", "766px Grid Mosaic", "GridMosaicDialog", null),
        ("btnSlotMachineStatic", "766px Slot Machine (Image)", "SlotMachineDialog", false),
        ("btnSlotMachineGif", "766px Slot Machine (GIF)", "SlotMachineDialog", true),
        ("btnQuicksandStatic", "Quicksand (Image)", "QuicksandDialog", false),
        ("btnQuicksandGif", "Quicksand (GIF)", "QuicksandDialog", true),
        ("btnRippleStatic", "Water Ripple (Image)", "RippleDialog", false),
        ("btnRippleGif", "Water Ripple (GIF)", "RippleDialog", true),
        ("btnWindStatic", "Wind Sway (Image)", "WindDialog", false),
        ("btnWindGif", "Wind Sway (GIF)", "WindDialog", true),
        ("btnRainStatic", "Rain Overlay (Image)", "RainDialog", false),
        ("btnRainGif", "Rain Overlay (GIF)", "RainDialog", true),
        ("btnWaterStatic", "Water Fill (Image)", "WaterDialog", false),
        ("btnWaterGif", "Water Fill (GIF)", "WaterDialog", true),
        ("btnMorphTransition", "Morph A→B", "MorphTransitionDialog", null),
    };

    [Fact]
    public void Buttons_OpenTheDialogTheyName_AndCancellingDoesNothing()
    {
        RunSync(ui =>
        {
            Show(ui.Form).SwitchLanguage("en");
            foreach (var (button, caption, dialogName, gifMode) in DialogButtons)
            {
                Assert.StartsWith(caption, Get<Button>(ui.Form, button).Text);
                ClickAndUse(ui.Form, button, dialog =>
                {
                    Assert.Equal((button, dialogName), (button, dialog.GetType().Name));
                    if (gifMode != null)
                    {
                        Assert.Equal((button, gifMode), (button, Get<ComboBox>(dialog, "cmbGifPlayMode").Visible));
                    }
                });
                Assert.Empty(ui.Messages);
                Assert.True(ui.Form.Enabled);
                Assert.Equal("Ready", ui.Form.lblStatus.Text);
            }
        });
    }

    // Some operations check their input before they start, others fail while running: either way the user
    // is told once and can carry on.
    [Theory]
    [InlineData("btnMerge2to5GifToOne", "txtOutputPath")]
    [InlineData("btnConcatenateGifs", "txtOutputFile")]
    [InlineData("btnSlotMachineGif", "txtOutputPath", "txtInputPath")]
    [InlineData("btnRippleGif", "txtOutputPath", "txtInputPath")]
    [InlineData("btnScrollStaticImage", "txtOutputPath", "txtInputPath")]
    [InlineData("btnOverlayGIF", "txtOutputGif", "txtBaseGif", "txtOverlayGif")]
    public void Buttons_ReportAnUnreadableInputAndRecover(string button, string output, params string[] inputs)
    {
        using var dir = new TempDir();
        string bad = dir.File("bad.gif");
        File.WriteAllText(bad, "this is not an image");
        UiTestHost.Run(async ui =>
        {
            Show(ui.Form).SwitchLanguage("en");
            ClickAndUse(ui.Form, button, dialog =>
            {
                foreach (string field in inputs) Set(dialog, (field, bad));
                Set(dialog, (output, dir.File("out.gif")));
                if (inputs.Length == 0) Get<ListBox>(dialog, "lstGifFiles").Items.AddRange(new object[] { bad, bad });
                Click(dialog, "btnOK");
            });

            Assert.Equal(MessageBoxIcon.Error, (await ui.FirstMessage).Icon);
            Assert.Single(ui.Messages);
            Assert.True(ui.Form.Enabled);
            Assert.False(File.Exists(dir.File("out.gif")));
        });
    }

    [Fact]
    public void QuicksandButton_ProducesWhatTheDialogAskedFor()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 24, 16, GifTestHelper.Ramp(4, 10));
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            Show(ui.Form).SwitchLanguage("en");
            ClickAndUse(ui.Form, "btnQuicksandGif", dialog =>
            {
                Set(dialog, ("txtInputPath", input), ("txtOutputPath", output), ("numDuration", 0.5), ("numFps", 10),
                    ("cmbGifPlayMode", "Flow, then play"), ("chkKeepSize", true));
                Click(dialog, "btnOK");
            });
            await ui.FirstMessage;
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.Equal((24u, 16u), (result[0].Width, result[0].Height));
        Assert.Equal(0.9, GifTestHelper.DurationSeconds(result), 3); // 0.5 s of flow, then the whole 0.4 s GIF
    }
}

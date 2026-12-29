using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;
using AppResources = SteamGifCropper.Properties.Resources;

namespace SteamGifCropper.Tests;

/// <summary>Drives the real dialogs (shown off-screen) through their controls.</summary>
public class DialogTests
{
    private static readonly Dictionary<string, Func<Form>> Dialogs = new()
    {
        ["Concatenate"] = () => new ConcatenateGifsDialog(),
        ["Merge"] = () => new MergeGifsDialog(),
        ["MergeFive"] = () => new MergeFiveGifsDialog(),
        ["Mp4"] = () => new Mp4ToGifDialog(),
        ["Overlay"] = () => new OverlayGifDialog(),
        ["Resize"] = () => new ResizeNfpsGifDialog(),
        ["Scroll"] = () => new ScrollStaticImageDialog(),
        ["Grid"] = () => new GridMosaicDialog(),
        ["SlotImage"] = () => new SlotMachineDialog(false),
        ["SlotGif"] = () => new SlotMachineDialog(true),
        ["Quicksand"] = () => new QuicksandDialog(true),
        ["Ripple"] = () => new RippleDialog(true),
        ["Wind"] = () => new WindDialog(true),
        ["Rain"] = () => new RainDialog(true),
        ["Water"] = () => new WaterDialog(true),
        ["Morph"] = () => new MorphTransitionDialog(),
        ["Main"] = () => new GifToolMainForm(),
    };

    public static TheoryData<string> DialogNames => new(Dialogs.Keys);

    private static T Show<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        return form;
    }

    private static T Get<T>(object owner, string field) =>
        (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(owner)!;

    private static void Click(Form form, string button) => Get<Button>(form, button).PerformClick();

    private static void RunSync(Action<UiTestHost.Session> body) => UiTestHost.Run(ui =>
    {
        body(ui);
        return Task.CompletedTask;
    });

    private static IEnumerable<string> LayoutProblems(Control container)
    {
        var controls = container.Controls.Cast<Control>().Where(c => c.Visible && c.Dock == DockStyle.None).ToList();
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            string id = $"{container.Name}/{(c.Name.Length > 0 ? c.Name : c.GetType().Name)} '{c.Text}'";
            bool caption = c is Label or CheckBox or RadioButton;
            if (caption && c.Height < c.Font.Height * 2 && c.PreferredSize.Width > c.Width + 1) yield return $"{id} is cut";
            if (c is Button && TextRenderer.MeasureText(c.Text, c.Font).Width > c.Width) yield return $"{id} is cut";
            if (c.Right > container.ClientSize.Width) yield return $"{id} leaves the container ({c.Right} > {container.ClientSize.Width})";
            foreach (var other in controls.Skip(i + 1).Where(o => o.Bounds.IntersectsWith(c.Bounds)))
            {
                yield return $"{id} overlaps {other.Name} '{other.Text}'";
            }
        }
        foreach (Control child in container.Controls)
        {
            if (child is GroupBox || child is Panel { Controls.Count: > 0 })
            {
                foreach (string problem in LayoutProblems(child)) yield return problem;
            }
        }
    }

    [Theory]
    [MemberData(nameof(DialogNames))]
    public void Captions_FitInEveryLanguage(string name)
    {
        RunSync(_ =>
        {
            var problems = new List<string>();
            try
            {
                foreach (string culture in new[] { "en", "zh-TW", "ja" })
                {
                    Program.InitializeLocalization(culture);
                    using var form = Show(Dialogs[name]());
                    var modes = form switch
                    {
                        MorphTransitionDialog => Get<ComboBox>(form, "cmbStyle"),
                        WindDialog => Get<ComboBox>(form, "cmbMode"),
                        _ => null,
                    };
                    for (int mode = 0; mode < (modes?.Items.Count ?? 1); mode++)
                    {
                        if (modes != null) modes.SelectedIndex = mode;
                        problems.AddRange(LayoutProblems(form).Select(p => $"[{culture} {mode}] {p}"));
                    }
                }
            }
            finally
            {
                Program.InitializeLocalization("en");
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        });
    }

    [Theory]
    [InlineData("Merge")]
    [InlineData("Mp4")]
    [InlineData("Overlay")]
    public void Ok_WithMissingInput_WarnsAndStaysOpen(string name)
    {
        RunSync(ui =>
        {
            using var form = Show(Dialogs[name]());
            Click(form, "btnOK");
            Assert.Single(ui.Messages);
            Assert.Equal(DialogResult.None, form.DialogResult);
            Assert.True(form.Visible);
        });
    }

    [Fact]
    public void Merge_KeepsTheOutputTheUserChose()
    {
        RunSync(_ =>
        {
            using var form = Show(new MergeGifsDialog());
            var files = Get<ListBox>(form, "lstGifFiles");
            var output = Get<TextBox>(form, "txtOutputPath");
            files.Items.AddRange(new object[] { @"C:\a\one.gif", @"C:\a\two.gif" });
            files.SelectedIndex = 0;
            Click(form, "btnRemoveSelected");
            Assert.Equal(@"C:\a\two_merged.gif", output.Text);

            DialogHelpers.SetConfirmedOutput(output, @"C:\mine\chosen.gif");
            files.Items.Add(@"C:\a\three.gif");
            files.SelectedIndex = 0;
            Click(form, "btnRemoveSelected");
            Assert.Equal(@"C:\mine\chosen.gif", output.Text);
        });
    }

    [Fact]
    public void Concatenate_ReferenceFollowsTheFileWhenReordering()
    {
        RunSync(_ =>
        {
            using var form = Show(new ConcatenateGifsDialog());
            var files = Get<ListBox>(form, "lstGifFiles");
            var fps = Get<ComboBox>(form, "cmbFpsReference");
            var palette = Get<ComboBox>(form, "cmbPaletteReference");
            files.Items.AddRange(new object[] { @"C:\a.gif", @"C:\b.gif", @"C:\c.gif", @"C:\x.gif" });
            files.SelectedIndex = 3;
            Click(form, "btnRemoveSelected"); // fills the reference lists
            fps.SelectedIndex = 1;
            palette.SelectedIndex = 2;

            files.SelectedIndex = 0;
            Click(form, "btnMoveDown"); // b, a, c
            Assert.Equal(("GIF 1: b", "GIF 3: c"), (fps.Text, palette.Text));

            files.SelectedIndex = 0;
            Click(form, "btnRemoveSelected"); // a, c
            Assert.Equal(("GIF 1: a", "GIF 2: c"), (fps.Text, palette.Text));
        });
    }

    [Fact]
    public void ConfirmOutput_ProtectsInputsAndExistingFiles()
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        File.WriteAllText(input, "");
        RunSync(ui =>
        {
            using var form = new Form();
            using var box = new TextBox { Text = output };
            Assert.True(DialogHelpers.ConfirmOutput(form, box, input));
            Assert.Empty(ui.Messages);

            File.WriteAllText(output, "");
            ui.Answer = DialogResult.No;
            Assert.False(DialogHelpers.ConfirmOutput(form, box, input));
            ui.Answer = DialogResult.Yes;
            Assert.True(DialogHelpers.ConfirmOutput(form, box, input));
            Assert.Equal(2, ui.Messages.Count);

            // Already agreed to in the save dialog: no second question.
            DialogHelpers.SetConfirmedOutput(box, output);
            Assert.True(DialogHelpers.ConfirmOutput(form, box, input));
            Assert.Equal(2, ui.Messages.Count);

            DialogHelpers.SetConfirmedOutput(box, input.ToUpperInvariant());
            Assert.False(DialogHelpers.ConfirmOutput(form, box, dir.File("other.gif"), input));
            Assert.Equal(AppResources.Dialog_OutputIsInput, ui.Messages[^1].Text);
        });
    }

    [Fact]
    public void Mp4_AsksBeforeReplacingAnExistingFile()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("clip.mp4"), "");
        File.WriteAllText(dir.File("clip.gif"), "");
        RunSync(ui =>
        {
            using var form = Show(new Mp4ToGifDialog());
            Get<TextBox>(form, "txtInputPath").Text = dir.File("clip.mp4");
            Get<TextBox>(form, "txtOutputPath").Text = dir.File("clip.gif");
            ui.Answer = DialogResult.No;
            Click(form, "btnOK");
            Assert.True(form.Visible);
            Assert.Equal(MessageBoxButtons.YesNo, Assert.Single(ui.Messages).Buttons);
        });
    }

    [Fact]
    public void Scroll_InputsMatchTheChosenMode()
    {
        RunSync(_ =>
        {
            using var form = Show(new ScrollStaticImageDialog());
            var fullCycle = Get<CheckBox>(form, "chkFullCycle");
            var auto = Get<CheckBox>(form, "chkAutoDuration");
            var duration = Get<NumericUpDown>(form, "numDuration");
            var moves = Get<NumericUpDown>(form, "numMoveCount");
            var step = Get<NumericUpDown>(form, "numStep");

            // A leftover duration must not hide the move count once it no longer applies.
            fullCycle.Checked = true;
            duration.Value = 10;
            Assert.False(step.Visible);
            fullCycle.Checked = false;
            Assert.True(moves.Visible && step.Visible);

            // Automatic duration must not survive a change to an input that does not support it.
            Get<TextBox>(form, "txtInputPath").Text = @"C:\a.GIF";
            fullCycle.Checked = true;
            auto.Checked = true;
            Assert.True(auto.Visible && !duration.Enabled);
            Get<TextBox>(form, "txtInputPath").Text = @"C:\a.png";
            Assert.True(!auto.Checked && !auto.Visible && duration.Enabled);

            step.Value = 500;
            moves.Value = 3000;
        });
    }

    [Fact]
    public void Overlay_StartPositionStaysEditableWithMovement()
    {
        using var dir = new TempDir();
        string path = CreateSmallFirstFrameGif(dir.File("sub.gif"));
        RunSync(ui =>
        {
            using var form = Show(new OverlayGifDialog());
            Get<CheckBox>(form, "chkEnableMovement").Checked = true;
            Assert.True(Get<NumericUpDown>(form, "numStaticX").Enabled);
            Assert.False(Get<CheckBox>(form, "chkResampleBase").Enabled);

            form.SelectBaseGif(path);
            Assert.Equal((39m, 29m), (Get<NumericUpDown>(form, "numStaticX").Maximum, Get<NumericUpDown>(form, "numStaticY").Maximum));
            ui.AssertNoErrors();
        });
    }

    [Fact]
    public void Resize_LockedRatioStaysInRange()
    {
        using var dir = new TempDir();
        string path = GifTestHelper.CreateColorGif(dir.File("tall.gif"), 2, 400, GifTestHelper.Ramp(2, 300));
        RunSync(ui =>
        {
            using var form = Show(new ResizeNfpsGifDialog());
            var width = Get<NumericUpDown>(form, "numWidth");
            var height = Get<NumericUpDown>(form, "numHeight");
            form.LoadGif(path);
            ui.AssertNoErrors();
            Assert.Equal((2, 400, 1), (form.NewWidth, form.NewHeight, form.NewFps)); // 0.33 fps -> 1

            width.Value = 100;
            Assert.Equal(height.Maximum, height.Value);
            height.Value = 800; // the lock must still work
            Assert.Equal(4, width.Value);
        });
    }

    [Fact]
    public void Resize_UnreadableFileIsReportedAndNotSelected()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("bad.gif"), "not a gif");
        RunSync(ui =>
        {
            using var form = Show(new ResizeNfpsGifDialog());
            form.LoadGif(dir.File("bad.gif"));
            Assert.Equal(MessageBoxIcon.Error, Assert.Single(ui.Messages).Icon);
            Assert.Equal("", form.InputGifPath);
            Assert.True(Get<TextBox>(form, "txtGifPath").ReadOnly);
        });
    }

    // 40x30 canvas whose first frame covers only (5,5)-(15,15).
    private static string CreateSmallFirstFrameGif(string path)
    {
        using var frames = new MagickImageCollection
        {
            new MagickImage(MagickColors.Red, 10, 10) { AnimationDelay = 10, Page = new MagickGeometry(5, 5, 40, 30) },
            new MagickImage(MagickColors.Blue, 10, 10) { AnimationDelay = 10, Page = new MagickGeometry(20, 10, 40, 30) },
        };
        frames.Write(path);
        return path;
    }

    [Fact]
    public void GifInfo_ReportsCanvasAndPlaybackRate()
    {
        using var dir = new TempDir();
        string path = CreateSmallFirstFrameGif(dir.File("sub.gif"));
        byte[] steam = File.ReadAllBytes(path);
        steam[^1] = 0x21;
        File.WriteAllBytes(path, steam);

        var info = GifInfo.Read(path);

        Assert.Equal((new Size(40, 30), 2, 10.0), (info.Size, info.Frames, info.Fps));
    }

    [Fact]
    public void RipplePicker_ShowsTheFirstFrameOnTheFullCanvas()
    {
        using var dir = new TempDir();
        string path = CreateSmallFirstFrameGif(dir.File("sub.gif"));
        using var bitmap = RippleDialog.RenderCanvasFrame0(path, true, out int width, out int height);
        Assert.Equal((40, 30), (width, height));
        Assert.Equal(0, bitmap.GetPixel(2, 2).A);
        Assert.Equal(Color.Red.ToArgb(), bitmap.GetPixel(8, 8).ToArgb());
    }
}

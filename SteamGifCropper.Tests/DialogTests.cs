using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;
using static SteamGifCropper.Tests.UiDriver;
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
                yield return $"{id} overlaps {other.Name} '{other.Text}' ({c.Bounds} / {other.Bounds}, {other.Font.Name} {other.Font.SizeInPoints}pt)";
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
    [InlineData(9)]
    [InlineData(12)]
    public void FitLabels_KeepsACaptionAboveItsField(int fontSize)
    {
        RunSync(_ =>
        {
            using var form = new Form { ClientSize = new Size(300, 120), Font = new Font("Segoe UI", fontSize) };
            var field = new ListBox { Location = new Point(14, 49), Size = new Size(180, 60) };
            var caption = new Label { Text = "Files:", Location = new Point(14, 30), Size = new Size(100, 20) };
            var button = new Button { Text = "Add", Location = new Point(200, 49), Size = new Size(90, 28) };
            form.Controls.AddRange(new Control[] { field, caption, button });
            DialogLayout.FitLabels(form);
            Assert.Equal(14, caption.Left);
            Assert.True(caption.Bottom <= field.Top, $"{caption.Bounds} / {field.Bounds}");
            Assert.Equal(new Rectangle(14, 49, 180, field.Height), field.Bounds);
            Assert.Equal(new Point(200, 49), button.Location);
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

    [Theory]
    [MemberData(nameof(DialogNames))]
    public void EveryTheme_KeepsTextReadable(string name)
    {
        RunSync(_ =>
        {
            using var form = Show(Dialogs[name]());
            foreach (bool dark in new[] { true, false, true })
            {
                ApplyTheme(form, dark);
                var unreadable = Descendants(form)
                    .Where(c => c is Label or ButtonBase or GroupBox or TextBoxBase or ListControl or UpDownBase)
                    .Where(c => !(TextColor(c).IsSystemColor && Background(c).IsSystemColor)) // up to Windows
                    .Where(c => Contrast(TextColor(c), Background(c)) < 3)
                    .Select(c => $"{c.Name} ({c.GetType().Name}) '{c.Text}': {TextColor(c)} on {Background(c)}").ToList();
                Assert.True(unreadable.Count == 0, $"dark={dark}\n" + string.Join("\n", unreadable));
            }
        });
    }

    // What the forms do when they open, for a theme of our choice instead of the one Windows is set to.
    private static void ApplyTheme(Form form, bool dark)
    {
        var own = form.GetType().GetMethod(dark ? "ApplyDarkThemeToControls" : "ApplyLightThemeToControls", BindingFlags.Instance | BindingFlags.NonPublic);
        if (own == null)
        {
            WindowsThemeManager.ApplyThemeToControl(form, dark);
            return;
        }
        form.BackColor = dark ? Color.FromArgb(32, 32, 32) : SystemColors.Control;
        form.ForeColor = dark ? Color.White : SystemColors.ControlText;
        own.Invoke(form, new object[] { form.Controls });
    }

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

    // The WCAG contrast ratio: 1 (invisible) to 21 (black on white).
    private static double Contrast(Color a, Color b)
    {
        static double Linear(byte v) => Math.Pow(v / 255.0, 2.2);
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B) + 0.05;
        double ratio = Luminance(a) / Luminance(b);
        return Math.Max(ratio, 1 / ratio);
    }

    private static Color TextColor(Control c) => c is LinkLabel link ? link.LinkColor : c.ForeColor;

    private static Color Background(Control c) => c.BackColor.A == 0 ? Background(c.Parent!) : c.BackColor;

    [Fact]
    public void Concatenate_TransitionChoicesMeanWhatTheySay()
    {
        using var dir = new TempDir();
        var expected = new (string, TransitionType)[]
        {
            ("No Transition", TransitionType.None), ("Fade", TransitionType.Fade), ("Cross fade", TransitionType.CrossFade),
            ("Slide ←", TransitionType.SlideLeft), ("Slide →", TransitionType.SlideRight),
            ("Slide ↑", TransitionType.SlideUp), ("Slide ↓", TransitionType.SlideDown),
            ("Zoom +", TransitionType.ZoomIn), ("Zoom −", TransitionType.ZoomOut),
            ("Iris ◯+", TransitionType.IrisOpen), ("Iris ◯−", TransitionType.IrisClose),
            ("Wipe →", TransitionType.WipeLeft), ("Wipe ←", TransitionType.WipeRight), ("Wipe ↘", TransitionType.WipeDiagonal),
            ("Dissolve", TransitionType.Dissolve), ("Blur dissolve", TransitionType.BlurDissolve),
            ("Dip to black", TransitionType.DipToBlack), ("Ripple", TransitionType.Ripple),
        };
        RunSync(_ =>
        {
            Program.InitializeLocalization("en");
            var actual = expected.Select(e =>
            {
                using var form = Show(new ConcatenateGifsDialog());
                Get<ListBox>(form, "lstGifFiles").Items.AddRange(new object[] { @"C:\a.gif", @"C:\b.gif" });
                Set(form, ("txtOutputFile", dir.File("out.gif")), ("cmbTransition", e.Item1), ("nudTransitionDuration", 1.5));
                Assert.Equal(e.Item2 != TransitionType.None, Get<NumericUpDown>(form, "nudTransitionDuration").Enabled);
                Click(form, "btnOK");
                Assert.Equal(1.5f, form.Settings.TransitionDuration);
                return (e.Item1, form.Settings.Transition);
            }).ToArray();
            Assert.Equal(expected, actual);
        });
    }

    [Fact]
    public void Concatenate_InputsReachTheEngine()
    {
        using var dir = new TempDir();
        string output = dir.File("out.gif");
        string[] files = { @"C:\a.gif", @"C:\b.gif", @"C:\c.gif" };
        RunSync(ui =>
        {
            GifConcatenationSettings Accept(params (string, object)[] inputs)
            {
                using var form = Show(new ConcatenateGifsDialog());
                var list = Get<ListBox>(form, "lstGifFiles");
                list.Items.AddRange(new object[] { files[0], files[1], files[2], @"C:\x.gif" });
                list.SelectedIndex = 3;
                Click(form, "btnRemoveSelected"); // fills the reference lists
                Set(form, ("txtOutputFile", output));
                Set(form, inputs);
                Click(form, "btnOK");
                Assert.Equal(DialogResult.OK, form.DialogResult);
                return form.Settings;
            }

            var reference = Accept(("rbFpsUseReference", true), ("cmbFpsReference", "GIF 3: c"), ("rbPaletteUseReference", true),
                ("cmbPaletteReference", "GIF 2: b"), ("chkStrongPaletteWeighting", false), ("chkUnifyDimensions", false),
                ("chkUseGifsicleOptimization", true));
            Assert.Equal((FpsUnificationMode.UseReference, 2), (reference.FpsMode, reference.ReferenceFpsGifIndex));
            Assert.Equal((PaletteUnificationMode.UseReference, 1), (reference.PaletteMode, reference.ReferencePaletteGifIndex));
            Assert.Equal((false, false, true), (reference.UseStrongPaletteWeighting, reference.UnifyDimensions, reference.UseGifsicleOptimization));
            Assert.Equal(files, reference.GifFilePaths);
            Assert.Equal(output, reference.OutputFilePath);

            var custom = Accept(("rbFpsCustom", true), ("nudCustomFps", 12));
            Assert.Equal((FpsUnificationMode.Custom, 12, PaletteUnificationMode.AutoMerge), (custom.FpsMode, custom.CustomFps, custom.PaletteMode));
            Assert.Equal(FpsUnificationMode.AutoHighest, Accept().FpsMode);
            Assert.Empty(ui.Messages);
        });
    }

    [Fact]
    public void Concatenate_NeedsTwoGifsAndAnOutput()
    {
        RunSync(ui =>
        {
            using var form = Show(new ConcatenateGifsDialog());
            var files = Get<ListBox>(form, "lstGifFiles").Items;
            files.Add(@"C:\a.gif");
            Set(form, ("txtOutputFile", @"C:\out.gif"));
            Click(form, "btnOK");
            files.Add(@"C:\b.gif");
            Set(form, ("txtOutputFile", ""));
            Click(form, "btnOK");
            Assert.Equal(new[] { AppResources.ConcatenateDialog_RequireMinGifs, AppResources.ConcatenateDialog_RequireOutput },
                ui.Messages.Select(m => m.Text));
            Assert.True(form.Visible);
        });
    }

    [Fact]
    public void MergeFive_NeedsExactlyFiveAndKeepsTheirOrder()
    {
        RunSync(ui =>
        {
            using var form = Show(new MergeFiveGifsDialog());
            var files = Get<ListBox>(form, "lstGifFiles");
            files.Items.AddRange(new object[] { "a", "b", "c", "d" });
            Click(form, "btnOK");
            Assert.Equal(DialogResult.None, form.DialogResult);
            files.Items.AddRange(new object[] { "e", "f" });
            Click(form, "btnOK");
            Assert.Equal(2, ui.Messages.Count);

            files.SelectedIndex = 5;
            Click(form, "btnMoveDown"); // already last
            Click(form, "btnMoveUp");
            Click(form, "btnMoveUp"); // a b c f d e
            files.SelectedIndex = 0;
            Click(form, "btnMoveUp"); // already first
            Click(form, "btnMoveDown"); // b a c f d e
            files.SelectedIndex = 2;
            Click(form, "btnRemoveSelected");
            Click(form, "btnOK");
            Assert.Equal(new[] { "b", "a", "f", "d", "e" }, form.SelectedFilePaths);
        });
    }

    [Fact]
    public void Mp4_TimesReachTheEngineAndTheFolderIsCreated()
    {
        using var dir = new TempDir();
        string input = dir.File("clip.mp4"), output = Path.Combine(dir.Path, "new", "clip.gif");
        File.WriteAllText(input, "");
        RunSync(ui =>
        {
            using var form = Show(new Mp4ToGifDialog());
            Set(form, ("txtInputPath", input), ("txtOutputPath", output), ("numStartMinutes", 2), ("numStartSeconds", 3),
                ("numStartMilliseconds", 40), ("numDurationSeconds", 4.25));
            Click(form, "btnOK");
            Assert.Empty(ui.Messages);
            Assert.Equal((input, output), (form.InputFilePath, form.OutputFilePath));
            Assert.Equal((123.04, 4.25), (form.StartTime.TotalSeconds, form.Duration.TotalSeconds));
            Assert.True(Directory.Exists(dir.File("new")));
        });
    }

    // Only the inputs that apply are passed on; the others are still filled in from another mode.
    [Theory]
    [InlineData("a.gif", false, false, 7, 0, 12)] // so many moves of so many pixels
    [InlineData("a.gif", true, false, 0, 5, 0)] // one cycle in 5 seconds
    [InlineData("a.gif", true, true, 7, 0, 0)] // one cycle in the length of the GIF
    public void Scroll_InputsReachTheEngine(string file, bool fullCycle, bool auto, int step, int duration, int moves)
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(file), "");
        RunSync(ui =>
        {
            Program.InitializeLocalization("en");
            using var form = Show(new ScrollStaticImageDialog());
            Set(form, ("txtInputPath", dir.File(file)), ("txtOutputPath", dir.File("out.gif")), ("numStep", 7), ("numMoveCount", 12),
                ("numDuration", 5), ("cmbDirection", "Left-Down"), ("chkFullCycle", fullCycle), ("chkAutoDuration", auto));
            Click(form, "btnOK");
            Assert.Empty(ui.Messages);
            Assert.Equal((step, duration, moves), (form.StepPixels, form.DurationSeconds, form.MoveCount));
            Assert.Equal((fullCycle, auto, ScrollDirection.LeftDown), (form.FullCycle, form.AutoDuration, form.Direction));
        });
    }

    [Fact]
    public void Scroll_DirectionChoicesMeanWhatTheySay()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.png"), "");
        var expected = new (string, ScrollDirection)[]
        {
            ("Right", ScrollDirection.Right), ("Left", ScrollDirection.Left), ("Down", ScrollDirection.Down), ("Up", ScrollDirection.Up),
            ("Left-Up", ScrollDirection.LeftUp), ("Left-Down", ScrollDirection.LeftDown),
            ("Right-Up", ScrollDirection.RightUp), ("Right-Down", ScrollDirection.RightDown),
        };
        RunSync(_ =>
        {
            Program.InitializeLocalization("en");
            Assert.Equal(expected, expected.Select(e =>
            {
                using var form = Show(new ScrollStaticImageDialog());
                Set(form, ("txtInputPath", dir.File("a.png")), ("txtOutputPath", dir.File("out.gif")), ("cmbDirection", e.Item1));
                Click(form, "btnOK");
                return (e.Item1, form.Direction);
            }).ToArray());
        });
    }

    [Fact]
    public void Overlay_InputsReachTheEngine()
    {
        using var dir = new TempDir();
        string back = dir.File("back.gif"), front = dir.File("front.gif"), output = dir.File("out.gif");
        File.WriteAllText(back, "");
        File.WriteAllText(front, "");
        RunSync(ui =>
        {
            Program.InitializeLocalization("en");
            using var form = Show(new OverlayGifDialog());
            Set(form, ("txtBaseGif", back), ("txtOverlayGif", front), ("txtOutputGif", output), ("numStaticX", 12), ("numStaticY", 34),
                ("chkEnableMovement", true), ("cmbDirection", "Right Up"), ("numStepPixels", 3), ("numMoveCount", 9), ("chkInfiniteMovement", true));
            Assert.False(Get<NumericUpDown>(form, "numMoveCount").Enabled);
            Click(form, "btnOK");
            Assert.Empty(ui.Messages);
            Assert.Equal((back, front, output), (form.BaseGifPath, form.OverlayGifPath, form.OutputGifPath));
            Assert.Equal((false, 12, 34), (form.UseStaticOverlay, form.StaticOverlayX, form.StaticOverlayY));
            Assert.Equal((ScrollDirection.RightUp, 3, 9, true), (form.MovementDirection, form.StepPixels, form.MoveCount, form.InfiniteMovement));

            using var still = Show(new OverlayGifDialog());
            Assert.False(Get<GroupBox>(still, "grpMovement").Enabled);
            Assert.Equal((true, true), (still.UseStaticOverlay, still.ResampleBaseFrames));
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

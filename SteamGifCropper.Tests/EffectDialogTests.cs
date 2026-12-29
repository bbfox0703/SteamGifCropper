using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using GifProcessorApp;
using static SteamGifCropper.Tests.UiDriver;

namespace SteamGifCropper.Tests;

/// <summary>
/// What the user enters in an effect dialog must be what the engine gets. Every input is given a value
/// other than its default, so one that is dropped on the way shows up as a difference.
/// </summary>
public class EffectDialogTests
{
    private const string InputRequired = "Please choose an input image.";
    private const string OutputRequired = "Please specify an output file.";

    // Captions are matched in English.
    private static void Run(Action<UiTestHost.Session> body) => RunSync(ui =>
    {
        Program.InitializeLocalization("en");
        body(ui);
    });

    private static readonly Dictionary<string, Func<bool, Form>> SingleInputDialogs = new()
    {
        ["Slot"] = gif => new SlotMachineDialog(gif),
        ["Quicksand"] = gif => new QuicksandDialog(gif),
        ["Ripple"] = gif => new RippleDialog(gif),
        ["Wind"] = gif => new WindDialog(gif),
        ["Rain"] = gif => new RainDialog(gif),
        ["Water"] = gif => new WaterDialog(gif),
    };

    public static TheoryData<string> SingleInputDialogNames => new(SingleInputDialogs.Keys);

    [Theory]
    [MemberData(nameof(SingleInputDialogNames))]
    public void Ok_RequiresAnExistingInputAndAFreeOutput(string name)
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        File.WriteAllText(input, "");
        File.WriteAllText(output, "");
        Run(ui =>
        {
            using var form = Show(SingleInputDialogs[name](true));
            Assert.Equal(InputRequired, ClickAndReadBox(ui, form, "btnOK"));

            Set(form, ("txtInputPath", dir.File("gone.gif")), ("txtOutputPath", output));
            Assert.Equal(InputRequired, ClickAndReadBox(ui, form, "btnOK"));

            Set(form, ("txtInputPath", input), ("txtOutputPath", ""));
            Assert.Equal(OutputRequired, ClickAndReadBox(ui, form, "btnOK"));

            Set(form, ("txtOutputPath", input));
            Click(form, "btnOK");
            Assert.Equal(MessageBoxButtons.OK, Assert.Single(ui.Messages).Buttons); // would replace its input

            Set(form, ("txtOutputPath", output));
            ui.Answer = DialogResult.No;
            Click(form, "btnOK");
            Assert.Equal(MessageBoxButtons.YesNo, ui.Messages[^1].Buttons);
            Assert.Equal((true, DialogResult.None), (form.Visible, form.DialogResult));

            ui.Answer = DialogResult.Yes;
            Click(form, "btnOK");
            Assert.Equal((false, DialogResult.OK), (form.Visible, form.DialogResult));
        });
    }

    [Fact]
    public void Morph_RequiresBothClips()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.gif"), "");
        File.WriteAllText(dir.File("b.gif"), "");
        Run(ui =>
        {
            using var form = Show(new MorphTransitionDialog());
            Set(form, ("txtInputA", dir.File("a.gif")), ("txtOutput", dir.File("out.gif")));
            Assert.Equal(InputRequired, ClickAndReadBox(ui, form, "btnOK"));

            Set(form, ("txtInputB", dir.File("b.gif")), ("txtOutput", dir.File("b.gif")));
            Click(form, "btnOK");
            Assert.Single(ui.Messages); // B is an input too: must not be replaced
            Assert.True(form.Visible);

            Set(form, ("txtOutput", dir.File("out.gif")));
            Click(form, "btnOK");
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void Water_FullLevelMustComeAfterTheStart()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("in.gif"), "");
        Run(ui =>
        {
            using var form = Show(new WaterDialog(false));
            Set(form, ("txtInputPath", dir.File("in.gif")), ("txtOutputPath", dir.File("out.gif")), ("numStart", 3), ("numFull", 3));
            Assert.Equal("Full level time must be later than the start time.", ClickAndReadBox(ui, form, "btnOK"));
            Assert.True(form.Visible);

            Set(form, ("numFull", 3.01));
            Click(form, "btnOK");
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    // The start offset only exists while an effect runs over a playing GIF; the length of a water fill
    // over a playing GIF is that of the GIF.
    [Theory]
    [InlineData("Slot", "numStart", true, false, false)]
    [InlineData("Quicksand", "numStart", true, false, false)]
    [InlineData("Wind", "numStart", true, false, false)]
    [InlineData("Rain", "numStart", true, false, false)]
    [InlineData("Water", "numDuration", false, true, true)]
    public void TimingInput_IsEnabledOnlyWhereItCounts(string name, string field, bool playing, bool frozen, bool image)
    {
        Run(_ =>
        {
            using var gif = Show(SingleInputDialogs[name](true));
            var mode = Get<ComboBox>(gif, "cmbGifPlayMode");
            bool Enabled() => Get<NumericUpDown>(gif, field).Enabled;
            Assert.True(mode.Visible);
            Assert.Equal(playing, Enabled());
            mode.SelectedIndex = 1;
            Assert.Equal(frozen, Enabled());
            mode.SelectedIndex = 0;
            Assert.Equal(playing, Enabled());

            using var still = Show(SingleInputDialogs[name](false));
            Assert.False(Get<ComboBox>(still, "cmbGifPlayMode").Visible);
            Assert.Equal(image, Get<NumericUpDown>(still, field).Enabled);
        });
    }

    [Fact]
    public void Slot_InputsReachTheEngine()
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        File.WriteAllText(input, "");
        Run(_ =>
        {
            using var form = Show(new SlotMachineDialog(true));
            Set(form, ("txtInputPath", input), ("txtOutputPath", output), ("numStart", 1.25), ("numDuration", 2.75),
                ("numDurVar", 11), ("numFps", 17), ("numSpins", 7), ("numSpinVar", 33), ("numBounce", 1.5), ("numHold", 6),
                ("cmbDirection", "Bottom → Top"), ("cmbGifPlayMode", "Spin, then play"));
            Click(form, "btnOK");

            Assert.Equivalent(new SlotMachineSettings
            {
                InputFilePath = input, OutputFilePath = output, IsGif = true, StartSeconds = 1.25, DurationSeconds = 2.75,
                DurationVariancePercent = 11, Fps = 17, Spins = 7, SpinsVariancePercent = 33, BounceSeconds = 1.5, HoldSeconds = 6,
                TopToBottom = false, PlayGifDuringSpin = false,
            }, GifProcessor.BuildSettings(form, true), strict: true);
        });
    }

    [Theory]
    [InlineData("Flow right →", QuicksandFlowAxis.Horizontal, true, new[] { "Bottom", "Top", "Middle" })]
    [InlineData("Flow left ←", QuicksandFlowAxis.Horizontal, false, new[] { "Bottom", "Top", "Middle" })]
    [InlineData("Flow down ↓", QuicksandFlowAxis.Vertical, true, new[] { "Right", "Left", "Middle" })]
    [InlineData("Flow up ↑", QuicksandFlowAxis.Vertical, false, new[] { "Right", "Left", "Middle" })]
    public void Quicksand_InputsReachTheEngine(string direction, QuicksandFlowAxis axis, bool positive, string[] bands)
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        File.WriteAllText(input, "");
        Run(_ =>
        {
            using var form = Show(new QuicksandDialog(true));
            var band = Get<ComboBox>(form, "cmbFastBand");
            band.SelectedIndex = 1;
            Set(form, ("cmbDirection", direction));
            Assert.Equal(bands, Choices(band));
            Assert.Equal(1, band.SelectedIndex); // the choice survives the change of names

            Set(form, ("txtInputPath", input), ("txtOutputPath", output), ("numLayers", 9), ("numDuration", 4.25), ("numStart", 1.5),
                ("numFps", 23), ("numMaxRevs", 21), ("numMinRevs", 5), ("numViscosity", 1.7), ("cmbGifPlayMode", "Flow, then play"),
                ("chkKeepSize", true));
            Click(form, "btnOK");

            Assert.Equivalent(new QuicksandSettings
            {
                InputFilePath = input, OutputFilePath = output, IsGif = true, Layers = 9, DurationSeconds = 4.25, StartSeconds = 1.5,
                Fps = 23, MaxRevolutions = 21, MinRevolutions = 5, FastBand = QuicksandFastBand.Top, Viscosity = 1.7,
                Axis = axis, FlowRight = positive, PlayGifDuringFlow = false, KeepOriginalSize = true,
            }, GifProcessor.BuildQuicksandSettings(form, true), strict: true);
        });
    }

    [Fact]
    public void Ripple_InputsReachTheEngine()
    {
        Run(_ =>
        {
            using var form = Show(new RippleDialog(true));
            Set(form, ("txtInputPath", "in.gif"), ("txtOutputPath", "out.gif"), ("numDuration", 2.5), ("numFps", 17),
                ("cmbGifPlayMode", "Freeze on frame 0"), ("numWaveSpeed", 330), ("numWavelength", 40), ("numStrength", 12.5),
                ("numSpatialDamping", 0.012), ("numTimeDamping", 1.5), ("numThreshold", 0.2), ("chkKeepSize", true));
            // Editing a drop switches it on; the third one is left alone.
            Get<NumericUpDown[]>(form, "numDropX")[1].Value = -20;
            Get<NumericUpDown[]>(form, "numDropY")[1].Value = 450;
            Get<NumericUpDown[]>(form, "numDropTime")[1].Value = 1.25m;
            Get<NumericUpDown[]>(form, "numDropIntensity")[1].Value = 2.5m;
            Get<CheckBox[]>(form, "chkDrops")[0].Checked = false;

            Assert.Equivalent(new RippleSettings
            {
                InputFilePath = "in.gif", OutputFilePath = "out.gif", IsGif = true, DurationSeconds = 2.5, Fps = 17,
                PlayGifDuringRipple = false, WaveSpeed = 330, Wavelength = 40, Strength = 12.5, SpatialDamping = 0.012,
                TimeDamping = 1.5, Threshold = 0.2, KeepOriginalSize = true, Drops = { new RippleDrop(-20, 450, 1.25, 2.5) },
            }, form.BuildSettings(true), strict: true);
        });
    }

    [Fact]
    public void Ripple_KeepingTheSizePlacesTheDefaultDropsInsideTheImage()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 5, 3, GifTestHelper.Ramp(1, 10));
        Run(_ =>
        {
            using var form = Show(new RippleDialog(true));
            Set(form, ("txtInputPath", input), ("chkKeepSize", true));
            var x = Get<NumericUpDown[]>(form, "numDropX");
            Assert.All(x, n => Assert.InRange(n.Value, 0, 4));
            Assert.All(Get<NumericUpDown[]>(form, "numDropY"), n => Assert.InRange(n.Value, 0, 2));
            Assert.Single(form.BuildSettings(true).Drops); // placing them does not switch them on

            // A position the user typed is not rolled again.
            x[0].Value = -50;
            Set(form, ("chkKeepSize", false), ("chkKeepSize", true));
            Assert.Equal(-50, x[0].Value);
        });
    }

    [Fact]
    public void RipplePicker_TranslatesTheClickToImageCoordinates()
    {
        // 2000x820 is shown at half size or less; the drop belongs on the full-size canvas.
        Run(_ =>
        {
            (int, int) Pick(Func<Size, Point> where)
            {
                using var canvas = new Bitmap(8, 8);
                using var form = Show(new RippleDropPickerForm(canvas, 2000, 820, 7, 9));
                Assert.Equal((7, 9), (form.PickedX, form.PickedY));
                var picture = Get<PictureBox>(form, "_pic");
                var at = where(picture.Size);
                typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(picture, new object[] { new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0) });
                Assert.Equal(DialogResult.OK, form.DialogResult);
                return (form.PickedX, form.PickedY);
            }

            var (x, y) = Pick(size => new Point(size.Width / 2, size.Height / 4));
            Assert.InRange(x, 998, 1002);
            Assert.InRange(y, 203, 207);
            Assert.Equal((0, 0), Pick(_ => new Point(0, 0)));
            Assert.Equal((1999, 819), Pick(size => new Point(size)));
        });
    }

    [Fact]
    public void Wind_InputsReachTheEngine()
    {
        Run(_ =>
        {
            using var form = Show(new WindDialog(true));
            Set(form, ("txtInputPath", "in.gif"), ("txtOutputPath", "out.gif"), ("numDuration", 7.5), ("numFps", 17), ("numStart", 1.25),
                ("cmbGifPlayMode", "Freeze on frame 0"), ("numWavelength", 90), ("numWaveSpeed", 410), ("numStrength", 22.5),
                ("numBend", 1.1), ("numFlutter", 0.55), ("chkKeepSize", true), ("cmbDirection", "From bottom ↑"),
                ("numNukeBlastStrength", 3.1), ("numNukeBlastDuration", 0.7), ("numNukeGap", 1.3),
                ("numNukeReverseStrength", 4.2), ("numNukeReverseDuration", 5.5));
            // Editing a gust switches it on; the third one is left alone.
            Get<NumericUpDown[]>(form, "numGustStart")[1].Value = 2.25m;
            Get<NumericUpDown[]>(form, "numGustDuration")[1].Value = 1.75m;
            Get<NumericUpDown[]>(form, "numGustPower")[1].Value = 3.5m;
            Get<CheckBox[]>(form, "chkGusts")[0].Checked = false;

            var expected = new WindSettings
            {
                InputFilePath = "in.gif", OutputFilePath = "out.gif", IsGif = true, DurationSeconds = 7.5, Fps = 17,
                EffectStartSeconds = 1.25, PlayGifDuringWind = false, Wavelength = 90, WaveSpeed = 410, Strength = 22.5,
                BendRatio = 1.1, FlutterRatio = 0.55, KeepOriginalSize = true, Direction = WindFromDirection.Bottom,
                NukeBlastStrength = 3.1, NukeBlastDuration = 0.7, NukeGap = 1.3, NukeReverseStrength = 4.2, NukeReverseDuration = 5.5,
                Gusts = { new WindGust(2.25, 1.75, 3.5) },
            };
            Assert.Equivalent(expected, form.BuildSettings(true), strict: true);

            Set(form, ("cmbMode", "Nuclear blast"));
            expected.Mode = WindMode.Nuclear;
            expected.Gusts.Clear();
            Assert.Equivalent(expected, form.BuildSettings(true), strict: true);
        });
    }

    [Fact]
    public void Wind_ShowsTheInputsOfTheChosenMode()
    {
        Run(_ =>
        {
            using var form = Show(new WindDialog(false));
            (bool, bool) Shown() => (Get<NumericUpDown[]>(form, "numGustPower")[2].Visible, Get<NumericUpDown>(form, "numNukeGap").Visible);
            Assert.Equal((true, false), Shown());
            Set(form, ("cmbMode", "Nuclear blast"));
            Assert.Equal((false, true), Shown());
            Set(form, ("cmbMode", "Normal (gusts)"));
            Assert.Equal((true, false), Shown());
        });
    }

    [Fact]
    public void Rain_InputsReachTheEngine()
    {
        Run(_ =>
        {
            using var form = Show(new RainDialog(true));
            Assert.False(Get<NumericUpDown>(form, "numFadeSeconds").Enabled);
            Set(form, ("txtInputPath", "in.gif"), ("txtOutputPath", "out.gif"), ("numDuration", 7.5), ("numFps", 17), ("numStart", 1.25),
                ("cmbGifPlayMode", "Freeze on frame 0"), ("chkKeepSize", true), ("numRainAmount", 77), ("cmbWindDir", "Right"),
                ("numWindStrength", 340), ("numDropLength", 31), ("chkFadeOut", true), ("numFadeSeconds", 2.25));
            Assert.True(Get<NumericUpDown>(form, "numFadeSeconds").Enabled);

            Assert.Equivalent(new RainSettings
            {
                InputFilePath = "in.gif", OutputFilePath = "out.gif", IsGif = true, DurationSeconds = 7.5, Fps = 17,
                EffectStartSeconds = 1.25, PlayGifDuringRain = false, KeepOriginalSize = true, RainAmount = 77,
                WindDirection = RainWindDirection.Right, WindStrength = 340, DropLength = 31, FadeOut = true, FadeOutSeconds = 2.25,
            }, form.BuildSettings(true), strict: true);
        });
    }

    [Fact]
    public void Water_InputsReachTheEngine()
    {
        Run(_ =>
        {
            using var form = Show(new WaterDialog(true));
            Set(form, ("txtInputPath", "in.gif"), ("txtOutputPath", "out.gif"), ("numDuration", 7.5), ("numFps", 17),
                ("cmbGifPlayMode", "Freeze on frame 0"), ("chkKeepSize", true), ("cmbDirection", "From top"), ("numStart", 1.25),
                ("numFull", 5.5), ("numFadeOut", 1.75), ("numRefraction", 9.5), ("numWobble", 13.5), ("numBubbleSize", 21),
                ("numLayers", 5), ("_bubbleColor", Color.FromArgb(10, 20, 30)));

            Assert.Equivalent(new WaterSettings
            {
                InputFilePath = "in.gif", OutputFilePath = "out.gif", IsGif = true, DurationSeconds = 7.5, Fps = 17,
                PlayGifDuringWater = false, KeepOriginalSize = true, Direction = WaterDirection.Down, StartSeconds = 1.25,
                FullSeconds = 5.5, FadeOutSeconds = 1.75, RefractionStrength = 9.5, SurfaceWobble = 13.5, BubbleSize = 21,
                Layers = 5, BubbleColorR = 10, BubbleColorG = 20, BubbleColorB = 30,
            }, form.BuildSettings(true), strict: true);
        });
    }

    [Fact]
    public void Morph_InputsReachTheEngine()
    {
        Run(_ =>
        {
            using var form = Show(new MorphTransitionDialog());
            Set(form, ("txtInputA", "a.gif"), ("txtInputB", "b.gif"), ("txtOutput", "out.gif"), ("cmbStyle", "Brick drop"),
                ("numPreRoll", 1.25), ("numMorph", 4.5), ("numFps", 17), ("chkKeepSize", true),
                ("numRainIntensity", 55), ("numDropSizeVar", 15), ("numSpreadRadius", 120), ("numSoftEdge", 21),
                ("numDivisions", 13), ("cmbFlipDir", "Left"),
                ("numSpotRadius", 205), ("numSpotSpeed", 720), ("numSpotExpand", 2.25),
                ("numJigsawPieces", 6), ("chkJigsawLines", false), ("_jigsawLineColor", Color.FromArgb(10, 20, 30)),
                ("numBrickPieces", 7), ("cmbBrickDir", "Up"), ("numBrickHeight", 12.5), ("numBrickG", 3.7), ("numBrickWeight", 2.4), ("numBrickHardness", 85),
                ("cmbWaterDir", "From top"), ("numWaterRefraction", 9.5), ("numWaterWobble", 13.5), ("numWaterSize", 21), ("numWaterLayers", 5),
                ("_waterBubbleColor", Color.FromArgb(40, 50, 60)));

            var expected = new MorphSettings
            {
                InputAPath = "a.gif", InputBPath = "b.gif", OutputPath = "out.gif", Style = MorphStyle.Brick,
                PreRollSeconds = 1.25, MorphSeconds = 4.5, Fps = 17, KeepOriginalSize = true,
                RainIntensity = 55, DropSizeVariationPct = 15, SpreadRadius = 120, SoftEdge = 21,
                Divisions = 13, FlipDirection = TileFlipDirection.Left,
                SpotlightRadius = 205, SpotlightSpeed = 720, SpotlightExpandSeconds = 2.25,
                JigsawShowLines = false, JigsawLineR = 10, JigsawLineG = 20, JigsawLineB = 30,
                BrickPieces = 7, BrickDirection = BrickDirection.Up, BrickTotalHeightM = 12.5, BrickGravity = 3.7, BrickWeight = 2.4, BrickHardness = 85,
                WaterDirection = WaterDirection.Down, WaterRefraction = 9.5, WaterWobble = 13.5, WaterBubbleSize = 21, WaterLayers = 5,
                WaterBubbleColorR = 40, WaterBubbleColorG = 50, WaterBubbleColorB = 60,
            };
            Assert.Equivalent(expected, form.BuildSettings(), strict: true);

            Set(form, ("cmbStyle", "Jigsaw")); // has its own count, passed on as Divisions
            expected.Style = MorphStyle.Jigsaw;
            expected.Divisions = 6;
            Assert.Equivalent(expected, form.BuildSettings(), strict: true);
        });
    }

    [Fact]
    public void Morph_ShowsTheInputsOfTheChosenStyle()
    {
        var expected = new (string Caption, MorphStyle Style, string Inputs)[]
        {
            ("Raindrop spread", MorphStyle.RaindropReveal, "numDropSizeVar numRainIntensity numSoftEdge numSpreadRadius"),
            ("Tile flip", MorphStyle.TileFlip, "cmbFlipDir numDivisions"),
            ("Spotlight", MorphStyle.Spotlight, "numSpotExpand numSpotRadius numSpotSpeed"),
            ("Jigsaw", MorphStyle.Jigsaw, "chkJigsawLines numJigsawPieces pnlJigsawColor"),
            ("Brick drop", MorphStyle.Brick, "cmbBrickDir numBrickG numBrickHardness numBrickHeight numBrickPieces numBrickWeight"),
            ("Water fill", MorphStyle.WaterFill, "cmbWaterDir numWaterLayers numWaterRefraction numWaterSize numWaterWobble pnlWaterBubbleColor"),
        };
        Run(_ =>
        {
            using var form = Show(new MorphTransitionDialog());
            string[] always = { "cmbStyle", "numPreRoll", "numMorph", "numFps", "chkKeepSize" };
            var inputs = form.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Where(f => f.FieldType == typeof(NumericUpDown) || f.FieldType == typeof(ComboBox) || f.FieldType == typeof(CheckBox) || f.FieldType == typeof(Panel))
                .Select(f => f.Name).Except(always).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            foreach (var (caption, style, shown) in expected)
            {
                Set(form, ("cmbStyle", caption));
                Assert.Equal(style, form.BuildSettings().Style);
                Assert.Equal(shown, string.Join(" ", inputs.Where(n => Get<Control>(form, n).Visible)));
            }

            // Without lines there is no line colour to choose.
            Assert.True(Get<Panel>(form, "pnlJigsawColor").Enabled);
            Set(form, ("chkJigsawLines", false));
            Assert.False(Get<Panel>(form, "pnlJigsawColor").Enabled);
        });
    }

    // The choices are passed on by position: each caption has to mean what the engine does.
    [Fact]
    public void DirectionChoices_MeanWhatTheySay()
    {
        Run(_ =>
        {
            void Check<T>(Form form, string combo, Func<T> read, params (string, T)[] expected)
            {
                Assert.Equal(expected.Select(e => e.Item1), Choices(Get<ComboBox>(form, combo)));
                foreach (var (caption, value) in expected)
                {
                    Set(form, (combo, caption));
                    Assert.Equal((caption, value), (caption, read()));
                }
            }

            using var wind = Show(new WindDialog(false));
            Check(wind, "cmbDirection", () => wind.BuildSettings(false).Direction,
                ("From left →", WindFromDirection.Left), ("From right ←", WindFromDirection.Right),
                ("From top ↓", WindFromDirection.Top), ("From bottom ↑", WindFromDirection.Bottom),
                ("From top-left ↘", WindFromDirection.TopLeft), ("From top-right ↙", WindFromDirection.TopRight),
                ("From bottom-left ↗", WindFromDirection.BottomLeft), ("From bottom-right ↖", WindFromDirection.BottomRight));

            using var rain = Show(new RainDialog(false));
            Check(rain, "cmbWindDir", () => rain.BuildSettings(false).WindDirection,
                ("None", RainWindDirection.None), ("Left", RainWindDirection.Left), ("Right", RainWindDirection.Right));

            var water = new[]
            {
                ("From bottom", WaterDirection.Up), ("From top", WaterDirection.Down),
                ("From left", WaterDirection.Left), ("From right", WaterDirection.Right),
            };
            using var fill = Show(new WaterDialog(false));
            Check(fill, "cmbDirection", () => fill.BuildSettings(false).Direction, water);

            using var morph = Show(new MorphTransitionDialog());
            Check(morph, "cmbWaterDir", () => morph.BuildSettings().WaterDirection, water);
            Check(morph, "cmbBrickDir", () => morph.BuildSettings().BrickDirection,
                ("Down", BrickDirection.Down), ("Up", BrickDirection.Up), ("Left", BrickDirection.Left), ("Right", BrickDirection.Right));
            Check(morph, "cmbFlipDir", () => morph.BuildSettings().FlipDirection,
                ("Random", TileFlipDirection.Random), ("Up", TileFlipDirection.Up), ("Down", TileFlipDirection.Down),
                ("Left", TileFlipDirection.Left), ("Right", TileFlipDirection.Right));
        });
    }

    [Theory]
    [InlineData(766, 4)]
    [InlineData(774, 5)]
    public void Grid_LineWidthStartsAsTheGapOfTheDetectedLayout(int width, int gap)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), width, 20, GifTestHelper.Ramp(2, 10));
        Run(_ =>
        {
            using var form = Show(new GridMosaicDialog());
            Set(form, ("numLineWidth", 9));
            form.SelectInput(input);
            Assert.Equal($"Detected: {width} × 20 px ✓", Get<Label>(form, "lblDetected").Text);

            Set(form, ("numColumns", 3), ("numRows", 2), ("rdoSolid", true));
            Assert.True(Get<Button>(form, "btnPickColor").Enabled);
            Click(form, "btnOK");
            Assert.Equal((DialogResult.OK, input, 3, 2, gap, GridLineStyle.Solid),
                (form.DialogResult, form.InputFilePath, form.ColumnsPerSlot, form.Rows, form.LineWidth, form.Style));
        });
    }

    [Theory]
    [InlineData(766, 40, 6, 1, 29, null)] // 5 lines of 29 leave 5 px of the 150 px slot
    [InlineData(766, 40, 6, 1, 30, "The grid lines do not fit.")]
    [InlineData(766, 40, 1, 5, 9, null)] // 4 lines of 9 leave 4 px of the height
    [InlineData(766, 40, 1, 5, 10, "The grid lines do not fit.")]
    [InlineData(100, 40, 1, 1, 1, "Width 100px is not supported")]
    public void Grid_RejectsLinesThatCoverTheImage(int width, int height, int columns, int rows, int line, string? problem)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), width, height, GifTestHelper.Ramp(1, 10));
        Run(ui =>
        {
            using var form = Show(new GridMosaicDialog());
            form.SelectInput(input);
            Set(form, ("numColumns", columns), ("numRows", rows), ("numLineWidth", line));
            string? box = ClickAndReadBox(ui, form, "btnOK");
            Assert.StartsWith(problem ?? "", box ?? "");
            Assert.Equal(problem == null, box == null);
            Assert.Equal(problem == null ? DialogResult.OK : DialogResult.None, form.DialogResult);
        });
    }
}

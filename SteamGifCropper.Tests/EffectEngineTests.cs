using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>
/// End-to-end runs of every effect through the real engine and the real main form. The shared contract
/// is docs/CreativeEffectsDevLog.md rule #9: an effect never truncates the source footage.
/// </summary>
public class EffectEngineTests
{
    private const int FrameCount = 10;
    private const int DelayCs = 10;                                   // 1.0 s of footage
    private const double SourceSeconds = FrameCount * DelayCs / 100.0;
    private const double WindowSeconds = 0.4;

    private static readonly Dictionary<string, Func<GifToolMainForm, string, string, bool, bool, double, Task>> Runners = new()
    {
        ["ripple"] = (form, input, output, isGif, playAlong, seconds) => GifProcessor.RunRipple(form, new RippleSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringRipple = playAlong,
            KeepOriginalSize = true, Fps = 10, DurationSeconds = seconds,
            TimeDamping = 40, // settles within the window; otherwise the engine extends it until it does
            Drops = { new RippleDrop(30, 20, 0, 1) },
        }),
        ["wind"] = (form, input, output, isGif, playAlong, seconds) => GifProcessor.RunWind(form, new WindSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringWind = playAlong,
            KeepOriginalSize = true, Fps = 10, DurationSeconds = seconds,
            Gusts = { new WindGust(0, seconds, 1) },
        }),
        ["rain"] = (form, input, output, isGif, playAlong, seconds) => GifProcessor.RunRain(form, new RainSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringRain = playAlong,
            KeepOriginalSize = true, Fps = 10, DurationSeconds = seconds,
        }),
        ["water"] = (form, input, output, isGif, playAlong, seconds) => GifProcessor.RunWater(form, new WaterSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringWater = playAlong,
            KeepOriginalSize = true, Fps = 10, DurationSeconds = seconds,
            StartSeconds = 0, FullSeconds = 0.2, FadeOutSeconds = 0.1,
        }),
        ["quicksand"] = (form, input, output, isGif, playAlong, seconds) => GifProcessor.RunQuicksand(form, new QuicksandSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringFlow = playAlong,
            KeepOriginalSize = true, Fps = 10, DurationSeconds = seconds, Layers = 4,
        }),
    };

    public static TheoryData<string> Effects => new(Runners.Keys);

    private static string CreateSource(TempDir dir) =>
        GifTestHelper.CreateColorGif(dir.File("in.gif"), 60, 40, GifTestHelper.Ramp(FrameCount, DelayCs));

    private static void RunEffect(string effect, string input, string output, bool isGif, bool playAlong)
    {
        UiTestHost.Run(async ui =>
        {
            await Runners[effect](ui.Form, input, output, isGif, playAlong, WindowSeconds);
            ui.AssertNoErrors();
            Assert.Single(ui.Messages);
            Assert.True(ui.Form.Enabled, "the form must be usable again afterwards");
        });
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void PlayAlong_KeepsFullLengthAndUntouchedTail(string effect)
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");

        RunEffect(effect, input, output, isGif: true, playAlong: true);

        using var source = GifTestHelper.Load(input);
        using var result = GifTestHelper.Load(output);
        Assert.Equal((60u, 40u), (result[0].Width, result[0].Height));
        Assert.Equal(SourceSeconds, GifTestHelper.DurationSeconds(result), 2);

        // The footage after the effect window plays to its end, unmodified.
        var expected = GifTestHelper.PixelAt(source[^1], 30, 20);
        GifTestHelper.AssertColor((expected.R, expected.G, expected.B), result[^1], 30, 20);
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void FrozenThenPlay_RunsEffectThenWholeGif(string effect)
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");

        RunEffect(effect, input, output, isGif: true, playAlong: false);

        using var result = GifTestHelper.Load(output);
        Assert.Equal(WindowSeconds + SourceSeconds, GifTestHelper.DurationSeconds(result), 1);
        GifTestHelper.AssertColor((240, 0, 0), result[^1], 30, 20);
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void StaticImage_ProducesAnimationOfRequestedLength(string effect)
    {
        using var dir = new TempDir();
        string input = dir.File("in.png"), output = dir.File("out.gif");
        using (var image = new MagickImage("gradient:red-blue", new MagickReadSettings { Width = 60, Height = 40 }))
        {
            image.Write(input);
        }

        RunEffect(effect, input, output, isGif: false, playAlong: false);

        using var result = GifTestHelper.Load(output);
        Assert.Equal((60u, 40u), (result[0].Width, result[0].Height));
        Assert.True(result.Count > 1, "expected an animation");
        Assert.Equal(WindowSeconds, GifTestHelper.DurationSeconds(result), 1);
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void UnreadableInput_ReportsErrorAndReenablesForm(string effect)
    {
        using var dir = new TempDir();
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await Runners[effect](ui.Form, dir.File("missing.gif"), output, true, true, WindowSeconds);
            var message = Assert.Single(ui.Messages);
            Assert.Equal(System.Windows.Forms.MessageBoxIcon.Error, message.Icon);
            Assert.True(ui.Form.Enabled);
        });
        Assert.False(System.IO.File.Exists(output));
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void DeclinedMemoryWarning_WritesNothingAndClaimsNoSuccess(string effect)
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            ui.Answer = System.Windows.Forms.DialogResult.No;
            using var limit = new MemoryLimit();
            await Runners[effect](ui.Form, input, output, true, false, 3000); // 30000 frames of 60 x 40: 550 MB
            Assert.Equal(System.Windows.Forms.MessageBoxButtons.YesNo, Assert.Single(ui.Messages).Buttons);
            Assert.True(ui.Form.Enabled);
        });
        Assert.False(System.IO.File.Exists(output));
    }

    // Effects are meant to be stacked: every one reads the optimized, partly transparent output of the last.
    [Theory]
    [InlineData(766, 150)]
    [InlineData(774, 151)]
    public void Effects_CanBeChainedAndThenSplit(int width, int lastPartWidth)
    {
        using var dir = new TempDir();
        string file = GifTestHelper.CreateColorGif(dir.File("0.gif"), width, 24, GifTestHelper.Ramp(FrameCount, DelayCs));
        UiTestHost.Run(async ui =>
        {
            foreach (string effect in Runners.Keys)
            {
                string next = dir.File(effect + ".gif");
                await Runners[effect](ui.Form, file, next, true, true, WindowSeconds);
                file = next;
            }
            string grid = dir.File("grid.gif");
            await GifProcessor.ApplyGridMosaic(ui.Form, file, grid, new GridMosaicSettings
            {
                ColumnsPerSlot = 2, Rows = 1, LineWidth = 4, Style = GridLineStyle.Transparent,
            });
            await GifProcessor.StartProcessing(ui.Form, grid);
            ui.AssertNoErrors();
        });

        using var chained = GifTestHelper.Load(dir.File("grid.gif"));
        Assert.Equal((uint)width, chained[0].Width);
        Assert.Equal(SourceSeconds, GifTestHelper.DurationSeconds(chained), 2);
        GifTestHelper.AssertColor((240, 0, 0), chained[^1], width - 1, 12);

        using var part = GifTestHelper.LoadSteamPart(dir.File("grid_Part5.gif"));
        part.Coalesce();
        Assert.Equal(SourceSeconds, GifTestHelper.DurationSeconds(part), 2);
        Assert.Equal((uint)lastPartWidth, part[0].Width);
        GifTestHelper.AssertColor((240, 0, 0), part[^1], lastPartWidth - 1, 12);
        Assert.Equal(0, GifTestHelper.PixelAt(part[^1], lastPartWidth / 2, 12).A); // the grid line
    }

    [Fact]
    public void Effects_FitTo766_UnlessOriginalSizeIsKept()
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.RunRain(ui.Form, new RainSettings
            {
                InputFilePath = input, OutputFilePath = output, IsGif = true, DurationSeconds = 0.2,
            });
            ui.AssertNoErrors();
        });
        using var result = GifTestHelper.Load(output);
        Assert.Equal(766u, result[0].Width);
        Assert.Equal(SourceSeconds, GifTestHelper.DurationSeconds(result), 2);
    }

    [Theory]
    [InlineData(true, true, 1.0)]   // plays along: length unchanged
    [InlineData(true, false, 0)]    // spins, then plays the whole GIF
    [InlineData(false, false, 0)]   // still image
    public void SlotMachine_KeepsAllFootageAndLocksOnTheOriginalPicture(bool isGif, bool playAlong, double exactSeconds)
    {
        using var dir = new TempDir();
        string input = isGif
            ? GifTestHelper.CreateColorGif(dir.File("in.gif"), 766, 30, GifTestHelper.Ramp(FrameCount, DelayCs))
            : dir.File("in.png");
        if (!isGif)
        {
            using var image = new MagickImage(new MagickColor(240, 0, 0), 766, 30);
            image.Write(input);
        }
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.RunSlotMachine(ui.Form, new SlotMachineSettings
            {
                InputFilePath = input, OutputFilePath = output, IsGif = isGif, PlayGifDuringSpin = playAlong,
                DurationSeconds = 0.4, DurationVariancePercent = 0, BounceSeconds = 0.1, Fps = 10, Spins = 1, HoldSeconds = 1,
            });
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.Equal(766u, result[0].Width);
        double seconds = GifTestHelper.DurationSeconds(result);
        if (exactSeconds > 0) Assert.Equal(exactSeconds, seconds, 2);
        else Assert.True(seconds >= 0.4 + SourceSeconds - 0.11, $"only {seconds:F2}s of output");
        GifTestHelper.AssertColor((240, 0, 0), result[^1], 383, 15);
    }

    public static TheoryData<MorphStyle> MorphStyles => new(Enum.GetValues<MorphStyle>());

    [Theory]
    [MemberData(nameof(MorphStyles))]
    public void Morph_PlaysPreRollThenAllOfB(MorphStyle style)
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 80, 60, GifTestHelper.Ramp(10, 10));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 80, 60, GifTestHelper.Ramp(10, 10, red: false));
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.RunMorph(ui.Form, new MorphSettings
            {
                InputAPath = a, InputBPath = b, OutputPath = output, Style = style, KeepOriginalSize = true,
                PreRollSeconds = 0.3, MorphSeconds = 0.5, Fps = 10, Divisions = 4,
                SpreadRadius = 30, SpotlightRadius = 15, SpotlightExpandSeconds = 0.2,
            });
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.Equal((80u, 60u), (result[0].Width, result[0].Height));
        Assert.Equal(0.3 + 1.0, GifTestHelper.DurationSeconds(result), 1); // pre-roll + B's full length

        var first = GifTestHelper.PixelAt(result[0], 40, 30);
        Assert.True(first.R > first.B, "starts on A");
        GifTestHelper.AssertColor((0, 0, 240), result[^1], 40, 30);
        GifTestHelper.AssertColor((0, 0, 240), result[^1], 2, 2);
    }
}

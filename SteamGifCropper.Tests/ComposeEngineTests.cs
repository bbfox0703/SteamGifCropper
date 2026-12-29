using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Timing, palette and footage rules of merge, concatenate, overlay, scroll, reverse and MP4 import.</summary>
public class ComposeEngineTests
{
    private static readonly MagickColor DeepRed = new(200, 0, 40);

    private static int[] Delays(MagickImageCollection c) => c.Select(f => (int)f.AnimationDelay).ToArray();

    private static void MakeSteamReady(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        data[^1] = 0x21;
        File.WriteAllBytes(path, data);
    }

    private static MagickImageCollection Concatenate(TempDir dir, Action<GifConcatenationSettings> configure, params string[] inputs)
    {
        var settings = new GifConcatenationSettings { OutputFilePath = dir.File("out.gif") };
        settings.GifFilePaths.AddRange(inputs);
        configure(settings);
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConcatenateGifs(ui.Form, settings);
            ui.AssertNoErrors();
            Assert.Single(ui.Messages);
        });
        return GifTestHelper.Load(settings.OutputFilePath);
    }

    // ---- merge ----

    [Fact]
    public void Merge_PlaysEachSourceAtItsOwnSpeed()
    {
        using var dir = new TempDir();
        // Both 10 fps, but the first is twice as long: the result must stop after 40 cs, not squeeze it.
        string longer = GifTestHelper.CreateColorGif(dir.File("a.gif"), 10, 10, GifTestHelper.Ramp(8, 10));
        string shorter = GifTestHelper.CreateColorGif(dir.File("b.gif"), 10, 20, GifTestHelper.Ramp(2, 20, red: false));
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeMultipleGifs(new() { longer, shorter }, dir.File("out.gif"), ui.Form);
            Assert.Equal(new[] { MessageBoxIcon.Information }, ui.Messages.Select(m => m.Icon));
        });

        using var result = GifTestHelper.Load(dir.File("out.gif"));
        using var source = GifTestHelper.Load(longer);
        Assert.Equal(new[] { 10, 10, 10, 10 }, Delays(result));
        Assert.Equal((20u, 20u), (result[0].Width, result[0].Height));
        for (int i = 0; i < 4; i++)
        {
            var p = GifTestHelper.PixelAt(source[i], 5, 5);
            GifTestHelper.AssertColor((p.R, p.G, p.B), result[i], 5, 5, tolerance: 3);
        }
        GifTestHelper.AssertColor((0, 0, 40), result[1], 15, 5, tolerance: 3);
        GifTestHelper.AssertColor((0, 0, 240), result[2], 15, 5, tolerance: 3);
    }

    [Fact]
    public void MergeFive_AcceptsStillsSteamPartsAndDifferentHeights()
    {
        using var dir = new TempDir();
        var inputs = new[]
        {
            GifTestHelper.CreateColorGif(dir.File("a.gif"), 153, 20, (MagickColors.Red, 0)),                               // still
            GifTestHelper.CreateColorGif(dir.File("b.gif"), 153, 160, (MagickColors.Lime, 200), (MagickColors.Blue, 200)), // slow, tall
            GifTestHelper.CreateColorGif(dir.File("c.gif"), 154, 20, (MagickColors.Blue, 25), (MagickColors.Red, 25)),     // shortest: 50 cs
            GifTestHelper.CreateColorGif(dir.File("d.gif"), 153, 20, (MagickColors.White, 30), (MagickColors.Gray, 30)),
            GifTestHelper.CreateColorGif(dir.File("e.gif"), 153, 20, (MagickColors.Yellow, 50), (MagickColors.Lime, 50)),
        };
        MakeSteamReady(inputs[4]);

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeAndSplitFiveGifs(ui.Form, inputs.ToList());
            ui.AssertNoErrors();
        });

        using var merged = GifTestHelper.Load(dir.File("a_merged.gif"));
        Assert.Equal((766u, 160u), (merged[0].Width, merged[0].Height));
        Assert.Equal(new[] { 25, 5, 20 }, Delays(merged));

        using var tallPart = GifTestHelper.LoadSteamPart(dir.File("a_merged_Part2.gif"));
        Assert.Equal(160, GifTestHelper.HeaderHeight(dir.File("a_merged_Part2.gif")));
        GifTestHelper.AssertColor((0, 255, 0), tallPart[0], 75, 155); // not cut to the first GIF's height
    }

    [Fact]
    public void MergeFive_NeverOverwritesAnExistingFile()
    {
        using var dir = new TempDir();
        string first = GifTestHelper.CreateColorGif(dir.File("a.gif"), 153, 10, (MagickColors.Red, 10), (MagickColors.Blue, 10));
        string source = dir.File("a_merged.gif"); // one of the sources has the default output name
        File.Copy(first, source);
        byte[] before = File.ReadAllBytes(source);

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeAndSplitFiveGifs(ui.Form, new() { first, source, first, first, first });
            ui.AssertNoErrors();
        });

        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.True(File.Exists(dir.File("a_merged_2.gif")));
    }

    // ---- concatenate ----

    [Fact]
    public void Concatenate_KeepsColoursAndLoopsForever()
    {
        using var dir = new TempDir();
        string a = dir.File("a.gif");
        using (var once = new MagickImageCollection())
        {
            once.Add(new MagickImage(DeepRed, 20, 20) { AnimationDelay = 10, AnimationIterations = 1 });
            once.Add(new MagickImage(MagickColors.Black, 20, 20) { AnimationDelay = 10 });
            once.Write(a);
        }
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 20, 20, (new MagickColor(20, 20, 20), 10), (MagickColors.Lime, 10));

        using var result = Concatenate(dir, _ => { }, a, b);
        Assert.Equal(0u, result[0].AnimationIterations);
        GifTestHelper.AssertColor((200, 0, 40), result[0], 10, 10, tolerance: 2);
        GifTestHelper.AssertColor((20, 20, 20), result[2], 10, 10, tolerance: 2);
    }

    [Fact]
    public void Concatenate_CustomFps_DrivesTheTransitionToo()
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 20, 20, GifTestHelper.Ramp(20, 3));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 20, 20, GifTestHelper.Ramp(20, 3, red: false));

        using var result = Concatenate(dir, s =>
        {
            s.FpsMode = FpsUnificationMode.Custom;
            s.CustomFps = 10;
            s.Transition = TransitionType.Fade;
            s.TransitionDuration = 0.3f;
        }, a, b);

        Assert.Equal(6 + 6 - 3, result.Count); // 60 cs per clip, 3 shared frames
        Assert.All(Delays(result), d => Assert.Equal(10, d));
    }

    [Theory]
    [InlineData(FpsUnificationMode.Custom, 60, new[] { 6, 6, 6, 6, 6, 10, 10, 10 })] // sampled every 2 cs: 1 cs would be played as 10 cs
    [InlineData(FpsUnificationMode.UseReference, 0, new[] { 6, 6, 6, 6, 6, 12, 12, 6 })] // exactly the reference's 6 cs, not 100/17
    public void Concatenate_UsesADelayPlayersHonour(FpsUnificationMode mode, int fps, int[] expectedDelays)
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 20, 20, GifTestHelper.Ramp(5, 6));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 20, 20, GifTestHelper.Ramp(3, 10, red: false));

        using var result = Concatenate(dir, s => { s.FpsMode = mode; s.CustomFps = fps; }, a, b);
        Assert.Equal(expectedDelays, Delays(result)); // repeats of a frame are written as one longer frame
        Assert.Equal(0.6, GifTestHelper.DurationSeconds(result), 2);
    }

    [Fact]
    public void Concatenate_ShortMiddleClip_NeverJumpsBack()
    {
        using var dir = new TempDir();
        string black = GifTestHelper.CreateColorGif(dir.File("a.gif"), 20, 20, Enumerable.Range(0, 10).Select(i => (new MagickColor((byte)i, 0, 0), 10)).ToArray());
        string ramp = GifTestHelper.CreateColorGif(dir.File("b.gif"), 20, 20, GifTestHelper.Ramp(10, 10));

        using var result = Concatenate(dir, s =>
        {
            s.Transition = TransitionType.WipeLeft;
            s.TransitionDuration = 1f;
        }, black, ramp, black);

        Assert.Equal(20, result.Count);
        // Column 0 shows the incoming clip throughout each wipe: frames 5-9 are the middle clip's first half.
        var reds = result.Skip(5).Take(5).Select(f => GifTestHelper.PixelAt(f, 0, 10).R).ToArray();
        Assert.Equal(reds.OrderBy(r => r), reds);
        // The last column shows the outgoing clip until the wipe ends: its second half, not its start again.
        Assert.True(GifTestHelper.PixelAt(result[10], 19, 10).R > reds[^1]);
    }

    [Fact]
    public void Concatenate_ReferencePalette_MapsTheOtherClipsToIt()
    {
        using var dir = new TempDir();
        string warm = GifTestHelper.CreateColorGif(dir.File("warm.gif"), 20, 20, (MagickColors.Red, 10), (MagickColors.Yellow, 10));
        string cold = GifTestHelper.CreateColorGif(dir.File("cold.gif"), 20, 20, (MagickColors.Transparent, 10), (MagickColors.Blue, 10));

        MagickImageCollection Join(int reference, bool strong) => Concatenate(dir, s =>
        {
            s.PaletteMode = PaletteUnificationMode.UseReference;
            s.ReferencePaletteGifIndex = reference;
            s.UseStrongPaletteWeighting = strong;
        }, warm, cold);

        using (var result = Join(0, strong: true))
        {
            GifTestHelper.AssertColor((255, 0, 0), result[0], 10, 10);
            Assert.Equal(0, GifTestHelper.PixelAt(result[2], 10, 10).A);
            Assert.Equal(0, GifTestHelper.PixelAt(result[3], 10, 10).B); // no blue in the reference
        }
        using (var result = Join(0, strong: false))
        {
            GifTestHelper.AssertColor((0, 0, 255), result[3], 10, 10); // blue was sampled too
        }
        using (var result = Join(1, strong: true))
        {
            GifTestHelper.AssertColor((0, 0, 255), result[3], 10, 10);
            Assert.NotEqual((255, 0, 0, 255), GifTestHelper.PixelAt(result[0], 10, 10));
        }
    }

    [Fact]
    public void Concatenate_AcceptsSteamPartsAndMixedSizes()
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 40, 20, (MagickColors.Red, 10), (MagickColors.Yellow, 10));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 10, 10, (MagickColors.Blue, 10), (MagickColors.Lime, 10));
        MakeSteamReady(a);
        byte[] before = File.ReadAllBytes(a);

        using var result = Concatenate(dir, s => s.UnifyDimensions = true, a, b);
        Assert.Equal(before, File.ReadAllBytes(a));
        Assert.All(result, f => Assert.Equal((40u, 20u), (f.Width, f.Height)));
        GifTestHelper.AssertColor((0, 0, 255), result[2], 20, 1);         // scaled to the full height...
        Assert.Equal(0, GifTestHelper.PixelAt(result[2], 2, 10).A);       // ...and centred
    }

    // ---- overlay ----

    [Fact]
    public void StaticOverlay_Resampled_LoopsTheOverlayUntilTheBaseEnds()
    {
        using var dir = new TempDir();
        using var baseGif = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("b.gif"), 4, 2, GifTestHelper.Ramp(8, 3)));
        using var overlay = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("o.gif"), 2, 2, (MagickColors.Black, 5), (MagickColors.White, 5)));
        using var result = new MagickImageCollection();
        GifProcessor.ProcessStaticOverlay(null, baseGif, overlay, result, 0, 0, resampleBase: true);

        Assert.Equal(new[] { 5, 5, 5, 5, 4 }, Delays(result)); // 24 cs, like the base
        GifTestHelper.AssertColor((0, 0, 0), result[4], 0, 0);
        Assert.Equal(GifTestHelper.PixelAt(baseGif[6], 3, 0), GifTestHelper.PixelAt(result[4], 3, 0));
    }

    [Fact]
    public void StaticOverlay_Resampled_WithAStillKeepsTheBase()
    {
        using var dir = new TempDir();
        using var baseGif = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("b.gif"), 4, 2, GifTestHelper.Ramp(6, 7)));
        using var logo = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("o.gif"), 2, 2, (MagickColors.White, 0)));
        using var result = new MagickImageCollection();
        GifProcessor.ProcessStaticOverlay(null, baseGif, logo, result, 0, 0, resampleBase: true);
        Assert.Equal(Delays(baseGif), Delays(result));
    }

    [Fact]
    public void MovingOverlay_RestsAfterItsMovesAndKeepsItsOwnSpeed()
    {
        using var dir = new TempDir();
        using var baseGif = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("b.gif"), 8, 2, GifTestHelper.Ramp(8, 5)));
        using var overlay = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("o.gif"), 1, 1, (MagickColors.Lime, 10), (MagickColors.Blue, 10)));
        using var result = new MagickImageCollection();
        GifProcessor.ProcessMovingOverlay(null, baseGif, overlay, result, ScrollDirection.Right, 2, moveCount: 3, infiniteMovement: false, 0, 0);

        Assert.Equal(Delays(baseGif), Delays(result)); // nothing truncated
        GifTestHelper.AssertColor((0, 255, 0), result[0], 0, 0);
        GifTestHelper.AssertColor((0, 255, 0), result[1], 2, 0); // still the first overlay frame after 5 cs
        GifTestHelper.AssertColor((0, 0, 255), result[2], 4, 0);
        GifTestHelper.AssertColor((0, 0, 255), result[7], 4, 0); // at rest while the base plays on
    }

    // ---- scroll ----

    // A white column at x = 0 on a dark ramp shows how far a frame has been scrolled.
    private static string CreateMarkedGif(string path, int width, params int[] delays)
    {
        using var clip = new MagickImageCollection();
        for (int i = 0; i < delays.Length; i++)
        {
            var frame = new MagickImage(new MagickColor((byte)(10 * i), 0, 60), (uint)width, 4) { AnimationDelay = (uint)delays[i] };
            using var marker = new MagickImage(MagickColors.White, 1, 4);
            frame.Composite(marker, 0, 0, CompositeOperator.Over);
            clip.Add(frame);
        }
        clip.Write(path);
        return path;
    }

    private static int Offset(IMagickImage<byte> frame) =>
        Enumerable.Range(0, (int)frame.Width).Single(x => GifTestHelper.PixelAt(frame, x, 0).G > 128);

    private static MagickImageCollection Scroll(string input, string output, int step, int seconds, bool fullCycle, int moves)
    {
        UiTestHost.Run(async ui =>
        {
            Assert.True(await Task.Run(() => GifProcessor.ScrollAnimatedGif(input, output, ScrollDirection.Right, step, seconds, fullCycle, moves, ui.Form)));
            ui.AssertNoErrors();
        });
        return GifTestHelper.Load(output);
    }

    [Theory]
    [InlineData(new[] { 7, 7, 7, 7, 7, 7 }, 15)]    // 15 * 7 cs is the first frame end past 1 s
    [InlineData(new[] { 60, 5, 5, 5, 5, 5 }, 7)]    // irregular: 85 cs per pass, so 1 s is reached in the second one
    [InlineData(new[] { 0, 0, 0, 0 }, 10)]          // no delay plays at 10 cs
    public void ScrollAnimatedGif_TimedScrollCompletesTheCycleThenPlaysOn(int[] delays, int scrollFrames)
    {
        using var dir = new TempDir();
        string input = CreateMarkedGif(dir.File("in.gif"), 40, delays);
        using var result = Scroll(input, dir.File("out.gif"), 0, 1, true, 0);

        Assert.Equal(scrollFrames + delays.Length - scrollFrames % delays.Length, result.Count);
        var offsets = result.Select(Offset).ToArray();
        Assert.Equal(offsets.Take(scrollFrames - 1).OrderBy(o => o), offsets.Take(scrollFrames - 1));
        Assert.True(offsets[scrollFrames - 2] > 0);
        Assert.All(offsets.Skip(scrollFrames - 1), o => Assert.Equal(0, o));
        Assert.InRange(result.Take(scrollFrames).Sum(f => (int)f.AnimationDelay), 100, 100 + delays.Max());
    }

    [Fact]
    public void ScrollAnimatedGif_StepScroll_RestsAtItsLastPosition()
    {
        using var dir = new TempDir();
        string input = CreateMarkedGif(dir.File("in.gif"), 40, 10, 10, 10, 10, 10);
        using var moved = Scroll(input, dir.File("moved.gif"), 4, 0, false, 3);
        Assert.Equal(new[] { 0, 4, 8, 8, 8 }, moved.Select(Offset));

        using var cycle = Scroll(input, dir.File("cycle.gif"), 15, 0, true, 0);
        Assert.Equal(new[] { 0, 15, 30, 0, 0 }, cycle.Select(Offset));
    }

    [Fact]
    public void ScrollAnimatedGif_DeclinedMemoryWarning_WritesNothing()
    {
        using var dir = new TempDir();
        string input = CreateMarkedGif(dir.File("in.gif"), 500, 10, 10);
        UiTestHost.Run(async ui =>
        {
            ui.Answer = DialogResult.No;
            Assert.False(await Task.Run(() => GifProcessor.ScrollAnimatedGif(input, dir.File("out.gif"),
                ScrollDirection.Right, 1, 0, false, 500_000_000, ui.Form)));
            Assert.Single(ui.Messages);
        });
        Assert.False(File.Exists(dir.File("out.gif")));
    }

    [Fact]
    public void ScrollStaticImage_DeclinedMemoryWarning_WritesNothing()
    {
        using var dir = new TempDir();
        using var limit = new MemoryLimit();
        string input = dir.File("in.png");
        using (var image = new MagickImage(MagickColors.Red, 400, 400)) image.Write(input);
        UiTestHost.Run(async ui =>
        {
            ui.Answer = DialogResult.No;
            Assert.False(await Task.Run(() => GifProcessor.ScrollStaticImage(input, dir.File("out.gif"),
                ScrollDirection.Right, 1, 60, false, 0, 50, ui.Form)));
            Assert.Single(ui.Messages);
        });
        Assert.False(File.Exists(dir.File("out.gif")));
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    public void ScrollStaticImage_LastsTheRequestedTime(int fps)
    {
        using var dir = new TempDir();
        string input = dir.File("in.png");
        using (var image = new MagickImage("gradient:red-blue", new MagickReadSettings { Width = 8, Height = 64 })) image.Write(input);
        GifProcessor.ScrollStaticImage(input, dir.File("out.gif"), ScrollDirection.Down, 0, 2, true, 0, fps);

        using var result = GifTestHelper.Load(dir.File("out.gif"));
        Assert.Equal(2 * fps, result.Count);
        Assert.Equal(2.0, GifTestHelper.DurationSeconds(result), 2);
    }

    // ---- reverse / MP4 ----

    [Fact]
    public void ReverseWithMagick_HandlesDeltaFramesAndKeepsTiming()
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif");
        using (var clip = new MagickImageCollection())
        {
            for (int i = 0; i < 4; i++)
            {
                var frame = new MagickImage(MagickColors.Red, 40, 10) { AnimationDelay = (uint)(10 + i) };
                using var square = new MagickImage(MagickColors.Blue, 10, 10);
                frame.Composite(square, i * 10, 0, CompositeOperator.Over);
                clip.Add(frame);
            }
            clip.Optimize();
            Assert.True(clip[1].Width < 40, "the source must hold delta frames");
            clip.Write(input);
        }

        GifProcessor.ReverseWithMagick(null, input, dir.File("out.gif"));

        using var result = GifTestHelper.Load(dir.File("out.gif"));
        Assert.Equal(new[] { 13, 12, 11, 10 }, Delays(result));
        for (int f = 0; f < 4; f++)
        {
            for (int square = 0; square < 4; square++)
            {
                GifTestHelper.AssertColor(square == 3 - f ? (0, 0, 255) : (255, 0, 0), result[f], square * 10 + 5, 5);
            }
        }
    }

    [Fact]
    public void Mp4Retry_KeepsTheRequestedSegment()
    {
        using var dir = new TempDir();
        string input = dir.File("in.mp4");
        File.WriteAllBytes(input, new byte[1]);

        string Arguments(bool seekInput) => GifProcessor.BuildMp4ToGifArguments(input, dir.File("out.gif"),
            TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2), 10, seekInput).Arguments;

        foreach (bool seekInput in new[] { false, true })
        {
            string arguments = Arguments(seekInput);
            int inputAt = arguments.IndexOf("-i ", StringComparison.Ordinal);
            Assert.Equal(seekInput, arguments.IndexOf("-ss 00:00:03", StringComparison.Ordinal) is var ss && ss >= 0 && ss < inputAt);
            Assert.Equal(seekInput, arguments.IndexOf("-t 00:00:02", StringComparison.Ordinal) is var t && t >= 0 && t < inputAt);
            Assert.Contains("-ss 00:00:03", arguments);
            Assert.Contains("-t 00:00:02", arguments);
        }
    }
}

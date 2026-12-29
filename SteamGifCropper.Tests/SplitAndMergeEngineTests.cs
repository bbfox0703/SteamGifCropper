using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Split / merge / concatenate / overlay / scroll through the real engine and main form.</summary>
public class SplitAndMergeEngineTests
{
    private static readonly (string Name, MagickColor Color)[] Five =
    {
        ("a", new MagickColor(200, 0, 0)), ("b", new MagickColor(0, 200, 0)), ("c", new MagickColor(0, 0, 200)),
        ("d", new MagickColor(200, 200, 0)), ("e", new MagickColor(0, 200, 200)),
    };

    // Steam's layout. Written out here on purpose: changing it would misalign every published showcase.
    private static readonly Dictionary<int, (int Start, int End)[]> SteamRanges = new()
    {
        [766] = new[] { (0, 149), (154, 303), (308, 457), (462, 611), (616, 765) },
        [774] = new[] { (0, 149), (155, 305), (311, 461), (467, 617), (623, 773) },
    };

    [Theory]
    [InlineData(766)]
    [InlineData(774)]
    public void CropRanges_MatchSteamsLayout(int width) =>
        Assert.Equal(SteamRanges[width], GifProcessor.GetCropRanges((uint)width));

    [Theory]
    [InlineData(766, true)]
    [InlineData(774, true)]
    [InlineData(765, false)]
    [InlineData(770, false)]
    [InlineData(0, false)]
    public void OnlySteamWidthsCanBeSplit(int width, bool valid) =>
        Assert.Equal(valid, GifProcessor.IsValidCanvasWidth((uint)width));

    [Theory]
    [InlineData(766)]
    [InlineData(774)]
    public void SplitGif_WritesFiveSteamReadyParts(int width)
    {
        // The first and last column of every part are white, so a crop that is off by one shows.
        using var dir = new TempDir();
        string input = dir.File("in.gif");
        using (var source = new MagickImageCollection())
        {
            foreach (var (color, delay) in new[] { (MagickColors.Red, 7u), (MagickColors.Blue, 13u), (MagickColors.Lime, 20u) })
            {
                var frame = new MagickImage(color, (uint)width, 50) { AnimationDelay = delay, AnimationTicksPerSecond = 100 };
                using var line = new MagickImage(MagickColors.White, 1, 50);
                foreach (var (start, end) in SteamRanges[width])
                {
                    frame.Composite(line, start, 0, CompositeOperator.Copy);
                    frame.Composite(line, end, 0, CompositeOperator.Copy);
                }
                source.Add(frame);
            }
            source.Write(input);
        }

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.SplitGif(input, ui.Form, GifProcessor.GetCropRanges((uint)width), 50, default);
            ui.AssertNoErrors();
        });

        for (int i = 0; i < 5; i++)
        {
            string part = dir.File($"in_Part{i + 1}.gif");
            Assert.Equal(50, GifTestHelper.HeaderHeight(part));
            using var frames = GifTestHelper.LoadSteamPart(part);
            Assert.Equal(new[] { 7, 13, 20 }, frames.Select(f => (int)f.AnimationDelay));
            var (start, end) = SteamRanges[width][i];
            int last = end - start;
            Assert.Equal((uint)(last + 1), frames[0].Width);
            GifTestHelper.AssertColor((255, 255, 255), frames[0], 0, 25);
            GifTestHelper.AssertColor((255, 0, 0), frames[0], 1, 25);
            GifTestHelper.AssertColor((255, 0, 0), frames[0], last - 1, 25);
            GifTestHelper.AssertColor((255, 255, 255), frames[0], last, 25);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void MergeMultipleGifs_PlacesSourcesSideBySide(int count)
    {
        using var dir = new TempDir();
        var inputs = Five.Take(count)
            .Select(x => GifTestHelper.CreateColorGif(dir.File(x.Name + ".gif"), 20, 16, (x.Color, 10), (x.Color, 10)))
            .ToList();
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeMultipleGifs(inputs, output, ui.Form);
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.Equal((uint)(20 * count), result[0].Width);
        for (int i = 0; i < count; i++)
        {
            var c = Five[i].Color;
            GifTestHelper.AssertColor((c.R, c.G, c.B), result[^1], i * 20 + 10, 8);
        }
    }

    [Fact]
    public void MergeMultipleGifs_LeavesSteamTailSourcesUntouched()
    {
        using var dir = new TempDir();
        var inputs = Five.Take(2)
            .Select(x => GifTestHelper.CreateColorGif(dir.File(x.Name + ".gif"), 20, 16, (x.Color, 10)))
            .ToList();
        byte[] steam = File.ReadAllBytes(inputs[0]);
        steam[^1] = 0x21;
        File.WriteAllBytes(inputs[0], steam);
        byte[] other = File.ReadAllBytes(inputs[1]);

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeMultipleGifs(inputs, dir.File("out.gif"), ui.Form);
            ui.AssertNoErrors();
        });

        Assert.Equal(steam, File.ReadAllBytes(inputs[0]));
        Assert.Equal(other, File.ReadAllBytes(inputs[1]));
        Assert.True(File.Exists(dir.File("out.gif")));
    }

    [Fact]
    public void MergeAndSplitFiveGifs_ProducesMergedGifAndFiveParts()
    {
        using var dir = new TempDir();
        var inputs = Five
            .Select(x => GifTestHelper.CreateColorGif(dir.File(x.Name + ".gif"), 153, 40, (x.Color, 10), (x.Color, 10)))
            .ToList();

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeAndSplitFiveGifs(ui.Form, inputs);
            ui.AssertNoErrors();
            Assert.Single(ui.Messages);
        });

        using var merged = GifTestHelper.Load(dir.File("a_merged.gif"));
        Assert.Equal(766u, merged[0].Width);
        Assert.Equal(40u, merged[0].Height);
        for (int i = 0; i < 5; i++)
        {
            string part = dir.File($"a_merged_Part{i + 1}.gif");
            using var frames = GifTestHelper.LoadSteamPart(part);
            Assert.Equal(150u, frames[0].Width);
            Assert.Equal(40, GifTestHelper.HeaderHeight(part)); // same height as the sources
            var c = Five[i].Color;
            GifTestHelper.AssertColor((c.R, c.G, c.B), frames[0], 75, 20);
        }
    }

    public static TheoryData<TransitionType> Transitions => new(System.Enum.GetValues<TransitionType>());

    [Theory]
    [MemberData(nameof(Transitions))]
    public void ConcatenateGifs_JoinsClipsAndEndsOnTheLastOne(TransitionType transition)
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 40, 30, GifTestHelper.Ramp(10, 10));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 40, 30, GifTestHelper.Ramp(10, 10, red: false));
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConcatenateGifs(ui.Form, new GifConcatenationSettings
            {
                GifFilePaths = { a, b }, OutputFilePath = output, Transition = transition, TransitionDuration = 0.5f,
            });
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        double overlap = transition == TransitionType.None ? 0 : 0.5;
        Assert.Equal(2.0 - overlap, GifTestHelper.DurationSeconds(result), 1);
        var first = GifTestHelper.PixelAt(result[0], 20, 15);
        Assert.True(first.R > first.B, "starts on the first clip");
        GifTestHelper.AssertColor((0, 0, 240), result[^1], 20, 15, tolerance: 20);
    }

    [Fact]
    public void ConcatenateGifs_UnifyingFrameRates_KeepsEachClipsDuration()
    {
        using var dir = new TempDir();
        string slow = GifTestHelper.CreateColorGif(dir.File("slow.gif"), 20, 20, GifTestHelper.Ramp(5, 20));            // 1 s @ 5 fps
        string fast = GifTestHelper.CreateColorGif(dir.File("fast.gif"), 20, 20, GifTestHelper.Ramp(20, 5, red: false)); // 1 s @ 20 fps
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConcatenateGifs(ui.Form, new GifConcatenationSettings
            {
                GifFilePaths = { slow, fast }, OutputFilePath = output, FpsMode = FpsUnificationMode.AutoHighest,
            });
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.Equal(2.0, GifTestHelper.DurationSeconds(result), 1);
    }

    [Fact]
    public void ConcatenateGifs_AutoHighest_IgnoresStillsAndHeldFrames()
    {
        using var dir = new TempDir();
        var held = GifTestHelper.Ramp(10, 5);
        held[^1].Item2 = 300; // 20 fps with a 3 s hold on the last frame: 3.45 s
        string smooth = GifTestHelper.CreateColorGif(dir.File("smooth.gif"), 20, 20, held);
        string slow = GifTestHelper.CreateColorGif(dir.File("slow.gif"), 20, 20, GifTestHelper.Ramp(5, 20, red: false)); // 1 s
        string still = GifTestHelper.CreateColorGif(dir.File("still.gif"), 20, 20, (MagickColors.Lime, 2));
        string output = dir.File("out.gif");

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConcatenateGifs(ui.Form, new GifConcatenationSettings
            {
                GifFilePaths = { still, smooth, slow }, OutputFilePath = output, FpsMode = FpsUnificationMode.AutoHighest,
            });
            ui.AssertNoErrors();
        });

        using var result = GifTestHelper.Load(output);
        Assert.All(result.Take(10), f => Assert.Equal(5u, f.AnimationDelay)); // the smooth clip keeps 20 fps
        Assert.InRange(GifTestHelper.DurationSeconds(result), 4.4, 4.6);
    }

    private static MagickImageCollection Overlay(bool resampleBase, (MagickColor, int)[] baseFrames, (MagickColor, int)[] overlayFrames, int x = 0)
    {
        using var dir = new TempDir();
        using var baseGif = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("b.gif"), 4, 2, baseFrames));
        using var overlay = GifTestHelper.Load(GifTestHelper.CreateColorGif(dir.File("o.gif"), 2, 2, overlayFrames));
        var result = new MagickImageCollection();
        GifProcessor.ProcessStaticOverlay(null, baseGif, overlay, result, x, 0, resampleBase);
        return result;
    }

    [Fact]
    public void StaticOverlay_Resampled_UsesOverlayTimingAndAlignsBase()
    {
        using var result = Overlay(true,
            new[] { (MagickColors.Red, 10), (MagickColors.Blue, 10) },
            new[] { (MagickColors.Black, 5), (MagickColors.White, 5), (MagickColors.Black, 5), (MagickColors.White, 5) });

        Assert.Equal(new[] { 5, 5, 5, 5 }, result.Select(f => (int)f.AnimationDelay));
        GifTestHelper.AssertColor((255, 0, 0), result[1], 3, 0);
        GifTestHelper.AssertColor((0, 0, 255), result[2], 3, 0);
        GifTestHelper.AssertColor((255, 255, 255), result[1], 0, 0);
    }

    [Fact]
    public void StaticOverlay_AsIs_KeepsBaseTiming()
    {
        using var result = Overlay(false,
            new[] { (MagickColors.Red, 10), (MagickColors.Blue, 10) },
            new[] { (MagickColors.Black, 5), (MagickColors.White, 5), (MagickColors.Lime, 5), (MagickColors.Yellow, 5) });

        Assert.Equal(new[] { 10, 10 }, result.Select(f => (int)f.AnimationDelay));
        GifTestHelper.AssertColor((0, 0, 0), result[0], 0, 0);
        GifTestHelper.AssertColor((0, 255, 0), result[1], 0, 0);
    }

    [Theory]
    [InlineData(-1, 0, 1)]  // hangs off the left edge: only x = 0 is covered
    [InlineData(3, 3, 2)]   // hangs off the right edge: only x = 3 is covered
    public void StaticOverlay_PartlyOutside_IsClipped(int x, int covered, int uncovered)
    {
        using var result = Overlay(false, new[] { (MagickColors.Red, 10) }, new[] { (MagickColors.White, 10) }, x);
        GifTestHelper.AssertColor((255, 255, 255), result[0], covered, 0);
        GifTestHelper.AssertColor((255, 0, 0), result[0], uncovered, 0);
    }

    [Theory]
    [InlineData(ScrollDirection.Right)]
    [InlineData(ScrollDirection.LeftUp)]
    public void ScrollAnimatedGif_AutoDuration_KeepsLengthAndSize(ScrollDirection direction)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 40, 30, GifTestHelper.Ramp(8, 10));
        string output = dir.File("out.gif");
        UiTestHost.Run(ui => System.Threading.Tasks.Task.Run(() =>
            GifProcessor.ScrollAnimatedGif(input, output, direction, 0, 1, true, 0, ui.Form, autoDuration: true)));

        using var result = GifTestHelper.Load(output);
        Assert.Equal((40u, 30u), (result[0].Width, result[0].Height));
        Assert.Equal(0.8, GifTestHelper.DurationSeconds(result), 2);
    }

    [Fact]
    public void ConcatenateGifs_HeldFrame_StaysOneFrame()
    {
        using var dir = new TempDir();
        string fast = GifTestHelper.CreateColorGif(dir.File("fast.gif"), 20, 20, GifTestHelper.Ramp(5, 2));
        string held = GifTestHelper.CreateColorGif(dir.File("held.gif"), 20, 20, (MagickColors.Blue, 10), (MagickColors.Lime, 300));
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConcatenateGifs(ui.Form, new GifConcatenationSettings { GifFilePaths = { fast, held }, OutputFilePath = output });
            ui.AssertNoErrors();
        });
        using var result = GifTestHelper.Load(output);
        Assert.Equal(new[] { 2, 2, 2, 2, 2, 10, 300 }, result.Select(f => (int)f.AnimationDelay));
    }

    [Fact]
    public void EstimatePeakMemoryMB_CountsTwoRgbaCopies() =>
        Assert.Equal(800.0, GifProcessor.EstimatePeakMemoryMB(100, 1024, 1024), 3);

    [Fact]
    public void LargeMemoryWarning_PromptsOnlyForLargeJobsAndHonoursTheAnswer()
    {
        UiTestHost.Run(ui =>
        {
            ui.Answer = DialogResult.No;
            Assert.False(GifProcessor.ConfirmLargeMemory(ui.Form, 1e9, 1, 1, 1));
            ui.Answer = DialogResult.Yes;
            Assert.True(GifProcessor.ConfirmLargeMemory(ui.Form, 1e9, 1, 1, 1));
            Assert.True(GifProcessor.ConfirmLargeMemory(ui.Form, 1, 1, 1, 1));
            Assert.Equal(2, ui.Messages.Count); // the small job never prompts
            return System.Threading.Tasks.Task.CompletedTask;
        });
    }
}

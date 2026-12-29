using System.Linq;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

// The dynamic (overlap) transition engine: the frame counts the assembler relies on, and the rendered
// frames of every effect.
public class TransitionGeneratorTests
{
    private const int W = 32, H = 24;

    [Theory]
    [InlineData(0.5f, 10, 20, 20, 5)]
    [InlineData(0.3f, 10, 20, 20, 3)]
    [InlineData(0.5f, 6, 20, 20, 8)]    // counted from the real delay, not from a rounded fps
    [InlineData(0f, 10, 20, 20, 0)]     // no duration -> no transition
    [InlineData(2f, 10, 3, 8, 3)]       // limited by the shorter clip
    public void GetFrameCounts_TwoClips(float seconds, int delayCs, int from, int to, int expected) =>
        Assert.Equal(new[] { expected }, TransitionGenerator.GetFrameCounts(seconds, delayCs, new[] { from, to }));

    [Theory]
    [InlineData(new[] { 10, 10, 10 }, new[] { 5, 5 })]
    [InlineData(new[] { 20, 13, 20 }, new[] { 7, 6 })]
    [InlineData(new[] { 10, 1, 10 }, new[] { 1, 0 })]
    [InlineData(new[] { 10, 4, 4, 10 }, new[] { 2, 2, 2 })]
    [InlineData(new[] { 40, 40, 40 }, new[] { 10, 10 })]
    public void GetFrameCounts_TransitionsOfAMiddleClipDoNotOverlap(int[] clips, int[] expected) =>
        Assert.Equal(expected, TransitionGenerator.GetFrameCounts(1f, 10, clips));

    private static MagickImageCollection Clip(int frames, MagickColor color)
    {
        var clip = new MagickImageCollection();
        for (int i = 0; i < frames; i++) clip.Add(new MagickImage(color, W, H));
        return clip;
    }

    private static MagickImageCollection Render(TransitionType type, MagickColor from, MagickColor to, int frames = 5)
    {
        using var a = Clip(6, from);
        using var b = Clip(6, to);
        var result = new MagickImageCollection();
        foreach (var f in TransitionGenerator.RenderTransition(a, b, type, frames, 7, W, H)) result.Add(f);
        return result;
    }

    public static TheoryData<TransitionType> Effects =>
        new(System.Enum.GetValues<TransitionType>().Where(t => t != TransitionType.None));

    [Theory]
    [MemberData(nameof(Effects))]
    public void EveryEffect_HasTheRequestedSizeAndTimingAndEndsOnTheNextClip(TransitionType type)
    {
        using var frames = Render(type, MagickColors.Red, MagickColors.Blue);
        Assert.Equal(5, frames.Count);
        Assert.All(frames, f => Assert.Equal((32u, 24u, 7u), (f.Width, f.Height, f.AnimationDelay)));
        GifTestHelper.AssertColor((0, 0, 255), frames[^1], W / 2, H / 2);
    }

    [Theory]
    [InlineData(TransitionType.Fade)]
    [InlineData(TransitionType.CrossFade)]
    [InlineData(TransitionType.ZoomIn)]
    [InlineData(TransitionType.ZoomOut)]
    [InlineData(TransitionType.BlurDissolve)]
    [InlineData(TransitionType.Ripple)]
    public void BlendingEffects_StartOnTheFirstClipAndMixHalfway(TransitionType type)
    {
        using var frames = Render(type, MagickColors.Red, MagickColors.Blue);
        GifTestHelper.AssertColor((255, 0, 0), frames[0], W / 2, H / 2);
        GifTestHelper.AssertColor((128, 0, 128), frames[2], W / 2, H / 2);
    }

    [Fact]
    public void ZoomOut_StartsOnTheUnscaledFirstClip()
    {
        using var marked = new MagickImage(MagickColors.Red, W, H);
        using (var corner = new MagickImage(MagickColors.Lime, 4, 4)) marked.Composite(corner, 0, 0, CompositeOperator.Over);
        using var a = new MagickImageCollection { marked.Clone(), marked.Clone(), marked.Clone() };
        using var b = Clip(3, MagickColors.Blue);
        using var first = TransitionGenerator.RenderTransition(a, b, TransitionType.ZoomOut, 3, 7, W, H).First();
        GifTestHelper.AssertColor((0, 255, 0), first, 1, 1); // would be zoomed off the canvas at 2x
    }

    [Fact]
    public void DipToBlack_PassesThroughBlack()
    {
        using var frames = Render(TransitionType.DipToBlack, MagickColors.Red, MagickColors.Blue);
        GifTestHelper.AssertColor((255, 0, 0), frames[0], 16, 12);
        GifTestHelper.AssertColor((128, 0, 0), frames[1], 16, 12);
        GifTestHelper.AssertColor((0, 0, 0), frames[2], 16, 12);
        GifTestHelper.AssertColor((0, 0, 128), frames[3], 16, 12);
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void EveryEffect_KeepsTheNextClipsTransparency(TransitionType type)
    {
        using var frames = Render(type, MagickColors.Red, MagickColors.Transparent);
        Assert.Equal(0, GifTestHelper.PixelAt(frames[^1], W / 2, H / 2).A);
    }

    [Fact]
    public void Wipe_RevealsTransparentAreasAsTransparentNotBlack()
    {
        using var frames = Render(TransitionType.WipeLeft, MagickColors.Red, MagickColors.Transparent);
        Assert.Equal(0, GifTestHelper.PixelAt(frames[2], 2, 12).A);
        GifTestHelper.AssertColor((255, 0, 0), frames[2], 30, 12);
    }

    [Fact]
    public void Ripple_IsUndistortedAtBothEnds()
    {
        using var pattern = new MagickImage("pattern:checkerboard", new MagickReadSettings { Width = W, Height = H });
        using var clip = new MagickImageCollection();
        for (int i = 0; i < 5; i++) clip.Add(pattern.Clone());

        var frames = TransitionGenerator.RenderTransition(clip, clip, TransitionType.Ripple, 5, 10, W, H).ToList();

        Assert.True(frames[0].Compare(pattern, ErrorMetric.RootMeanSquared) < 0.01);
        Assert.True(frames[2].Compare(pattern, ErrorMetric.RootMeanSquared) > 0.01, "ripples in between");
        Assert.True(frames[4].Compare(pattern, ErrorMetric.RootMeanSquared) < 0.01);
        frames.ForEach(f => f.Dispose());
    }

    [Fact]
    public void GetFrameCounts_ShortestTransitionIsOneFrame_AndASingleClipHasNone()
    {
        Assert.Equal(new[] { 1 }, TransitionGenerator.GetFrameCounts(0.01f, 10, new[] { 5, 5 }));
        Assert.Empty(TransitionGenerator.GetFrameCounts(1f, 10, new[] { 5 }));
        Assert.Empty(TransitionGenerator.GetFrameCounts(1f, 10, System.Array.Empty<int>()));
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void EveryEffect_EndsOnExactlyTheNextClipsPicture(TransitionType type)
    {
        using var picture = new MagickImage("gradient:yellow-blue", new MagickReadSettings { Width = W, Height = H });
        using var to = new MagickImageCollection();
        for (int i = 0; i < 3; i++) to.Add(picture.Clone());
        using var from = Clip(3, MagickColors.Red);

        foreach (int count in new[] { 1, 3 }) // a single frame must not stop halfway either
        {
            using var frames = new MagickImageCollection();
            foreach (var f in TransitionGenerator.RenderTransition(from, to, type, count, 10, W, H)) frames.Add(f);
            foreach (var (x, y) in new[] { (0, 0), (W - 1, 0), (0, H - 1), (W - 1, H - 1), (W / 2, H / 2) })
            {
                var p = GifTestHelper.PixelAt(picture, x, y);
                GifTestHelper.AssertColor((p.R, p.G, p.B), frames[^1], x, y, tolerance: 1);
            }
        }
    }

    // Halfway through: which clip is where. L/R/T/B/C = left, right, top, bottom edge and centre.
    [Theory]
    [InlineData(TransitionType.SlideLeft, "R", "L")]        // the next clip comes in from the right
    [InlineData(TransitionType.SlideRight, "L", "R")]
    [InlineData(TransitionType.SlideUp, "B", "T")]
    [InlineData(TransitionType.SlideDown, "T", "B")]
    [InlineData(TransitionType.WipeLeft, "L", "R")]         // the next clip is uncovered from the left
    [InlineData(TransitionType.WipeRight, "R", "L")]
    [InlineData(TransitionType.IrisOpen, "C", "LR")]
    [InlineData(TransitionType.IrisClose, "LR", "C")]
    public void MovingEffects_ShowTheNextClipOnTheRightSideFirst(TransitionType type, string next, string previous)
    {
        using var frames = Render(type, MagickColors.Red, MagickColors.Blue);
        (int, int) At(char place) => place switch
        {
            'L' => (1, H / 2),
            'R' => (W - 2, H / 2),
            'T' => (W / 2, 1),
            'B' => (W / 2, H - 2),
            _ => (W / 2, H / 2),
        };
        foreach (char place in next) GifTestHelper.AssertColor((0, 0, 255), frames[2], At(place).Item1, At(place).Item2);
        foreach (char place in previous) GifTestHelper.AssertColor((255, 0, 0), frames[2], At(place).Item1, At(place).Item2);
    }

    [Fact]
    public void Dissolve_RevealsAboutHalfThePixelsHalfway()
    {
        using var frames = Render(TransitionType.Dissolve, MagickColors.Red, MagickColors.Blue);
        byte[] rgba = RgbaPixels.Read(frames[2]);
        int blue = Enumerable.Range(0, W * H).Count(i => rgba[i * 4 + 2] == 255);
        Assert.InRange(blue, W * H * 4 / 10, W * H * 6 / 10);
        Assert.Equal(W * H - blue, Enumerable.Range(0, W * H).Count(i => rgba[i * 4] == 255)); // whole pixels, no mixing
    }

    [Fact]
    public void BothClipsKeepPlayingDuringTheTransition()
    {
        using var from = new MagickImageCollection();
        using var to = new MagickImageCollection();
        for (int i = 0; i < 6; i++)
        {
            from.Add(new MagickImage(new MagickColor((byte)(i * 40), 0, 0), W, H));
            to.Add(new MagickImage(new MagickColor(0, 0, (byte)(i * 40)), W, H));
        }

        using var frames = new MagickImageCollection();
        foreach (var f in TransitionGenerator.RenderTransition(from, to, TransitionType.WipeLeft, 3, 10, W, H)) frames.Add(f);

        // Left edge: the next clip's first frames. Right edge: the previous clip's last ones, until the wipe is over.
        Assert.Equal(new[] { 0, 40, 80 }, frames.Select(f => GifTestHelper.PixelAt(f, 0, 5).B));
        Assert.Equal(new[] { 120, 160, 0 }, frames.Select(f => GifTestHelper.PixelAt(f, W - 1, 5).R));
    }

    [Fact]
    public void SmallerClip_IsCentredWithATransparentBorder()
    {
        using var from = Clip(2, MagickColors.Red);
        using var to = new MagickImageCollection { new MagickImage(MagickColors.Blue, 16, 12), new MagickImage(MagickColors.Blue, 16, 12) };
        using var last = TransitionGenerator.RenderTransition(from, to, TransitionType.SlideLeft, 1, 10, W, H).Single();

        foreach (var (x, y) in new[] { (8, 6), (23, 17) }) GifTestHelper.AssertColor((0, 0, 255), last, x, y);
        foreach (var (x, y) in new[] { (7, 6), (24, 17), (8, 5), (23, 18) }) Assert.Equal(0, GifTestHelper.PixelAt(last, x, y).A);
    }
}

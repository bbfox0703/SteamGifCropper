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
}

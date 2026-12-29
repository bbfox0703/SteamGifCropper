using System;
using System.Linq;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

/// <summary>Frame-timing rules shared by every operation: no drift, no unplayable delays, no lost frames.</summary>
public class GifTimingTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 100)]
    [InlineData(15, 7)]
    [InlineData(30, 3)]
    [InlineData(40, 3)]
    [InlineData(50, 2)]
    [InlineData(60, 2)]   // 1 cs would be played as 10 cs
    [InlineData(1000, 2)]
    public void DelayForFps_IsThePlayableDelayNearestToTheRate(int fps, int expected) =>
        Assert.Equal(expected, GifTiming.DelayForFps(fps));

    [Theory]
    [InlineData(7, 7)]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(40, 40)]
    [InlineData(60, 50)] // capped at 50 fps
    public void FrameDelayCs_OneSecondOfFramesLastsOneSecond(int fps, int framesPerSecond)
    {
        int[] delays = Enumerable.Range(0, 3 * framesPerSecond).Select(i => GifTiming.FrameDelayCs(i, fps)).ToArray();
        for (int second = 0; second < 3; second++)
        {
            Assert.Equal(100, delays.Skip(second * framesPerSecond).Take(framesPerSecond).Sum());
        }
        Assert.InRange(delays.Max() - delays.Min(), 0, 1);
        Assert.True(delays.Min() >= 2);
    }

    [Theory]
    [InlineData(1000, new long[] { 33, 33, 33 }, new[] { 3, 4, 3 })]       // 99 ms: the rounding error does not add up
    [InlineData(1000, new long[] { 4, 4, 4, 4 }, new[] { 1, 1, 1, 1 })]    // never rounded down to 0
    [InlineData(100, new long[] { 0, 5, 0 }, new[] { 10, 5, 10 })]         // no delay is played at 10 cs
    [InlineData(0, new long[] { 7, 0 }, new[] { 7, 10 })]                  // unknown unit: centiseconds
    [InlineData(1, new long[] { 2 }, new[] { 200 })]
    public void ToCentiseconds_KeepsTheLengthAndLeavesNoZeroDelay(int ticksPerSecond, long[] delays, int[] expected) =>
        Assert.Equal(expected, GifTiming.ToCentiseconds(delays.Select(d => (d, ticksPerSecond)).ToArray()));

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(4, 0, 0)]
    [InlineData(5, 1, 1)]   // a frame ends exactly where the next one starts
    [InlineData(14, 1, 1)]
    [InlineData(19, 2, 2)]
    [InlineData(20, 0, 2)]  // past the end: loops, or holds the last frame
    [InlineData(45, 1, 2)]
    public void FrameIndexAt_FindsTheFrameOnScreen(long elapsedCs, int looping, int playedOnce)
    {
        int[] delays = { 5, 10, 5 };
        Assert.Equal(looping, GifTiming.FrameIndexAt(delays, elapsedCs));
        Assert.Equal(playedOnce, GifTiming.FrameIndexAt(delays, elapsedCs, loop: false));
    }

    [Fact]
    public void FrameIndexAt_StillWithoutADelay_IsAlwaysItsOnlyFrame()
    {
        Assert.Equal(0, GifTiming.FrameIndexAt(new[] { 0 }, 1000));
        Assert.Equal(0, GifTiming.FrameIndexAt(new[] { 0 }, 1000, loop: false));
    }

    [Theory]
    [InlineData(new[] { 10, 10, 10 }, 5, new[] { 0, 0, 1, 1, 2, 2 })]
    [InlineData(new[] { 10, 10, 10 }, 10, new[] { 0, 1, 2 })]
    [InlineData(new[] { 10, 10, 10 }, 20, new[] { 0, 2 })]
    [InlineData(new[] { 2, 28 }, 10, new[] { 0, 1, 1 })]            // sampled by time, not by frame count
    [InlineData(new[] { 3 }, 10, new[] { 0 })]                      // shorter than one target frame
    [InlineData(new[] { 0 }, 10, new[] { 0 })]
    public void ResampleIndices_KeepsTheSpeed(int[] delays, int targetDelayCs, int[] expected) =>
        Assert.Equal(expected, GifTiming.ResampleIndices(delays, targetDelayCs));

    private static void AssertSteps((int DelayCs, int[] Frames)[] expected, params int[][] clips)
    {
        var steps = GifTiming.AlignClips(clips);
        Assert.Equal(expected.Select(s => s.DelayCs), steps.Select(s => s.DelayCs));
        Assert.Equal(expected.Select(s => s.Frames), steps.Select(s => s.FrameIndices));
    }

    [Fact]
    public void AlignClips_StepsAtEveryFrameChangeUntilTheShortestClipEnds() => AssertSteps(
        new[] { (10, new[] { 0, 0 }), (5, new[] { 1, 0 }), (5, new[] { 1, 1 }), (10, new[] { 2, 1 }) },
        new[] { 10, 10, 10, 10 }, new[] { 15, 15 });

    [Fact]
    public void AlignClips_SimultaneousChangesShareAStep() => AssertSteps(
        new[] { (10, new[] { 0, 0 }), (10, new[] { 1, 1 }) },
        new[] { 10, 10 }, new[] { 10, 10 });

    [Fact]
    public void AlignClips_StillsHoldAndDoNotLimitTheLength() => AssertSteps(
        new[] { (20, new[] { 0, 0 }), (30, new[] { 0, 1 }) },
        new[] { 5 }, new[] { 20, 30 });

    [Theory]
    [InlineData(0, 0, 10)] // no delay at all: as a browser would play it
    [InlineData(5, 30, 30)]
    public void AlignClips_OnlyStills_IsOneFrame(int first, int second, int expectedDelay) => AssertSteps(
        new[] { (expectedDelay, new[] { 0, 0 }) }, new[] { first }, new[] { second });

    [Fact]
    public void AlignClips_AlmostSimultaneousChanges_AreShownTogether()
    {
        // 10 and 11 cs: a 1 cs step would be played as 10 cs, but both clips must still change here.
        AssertSteps(new[] { (10, new[] { 0, 0 }), (10, new[] { 1, 1 }) }, new[] { 10, 10 }, new[] { 11, 11 });
    }

    [Fact]
    public void AlignClips_SlightlyDifferentRates_SkipNoFrame()
    {
        int[] tenFps = Enumerable.Repeat(10, 11).ToArray(), nineFps = Enumerable.Repeat(11, 10).ToArray(); // 110 cs each
        var steps = GifTiming.AlignClips(new[] { tenFps, nineFps });

        Assert.Equal(110, steps.Sum(s => s.DelayCs));
        Assert.All(steps, s => Assert.True(s.DelayCs >= 2));
        Assert.Equal(Enumerable.Range(0, 11), steps.Select(s => s.FrameIndices[0]).Distinct());
        Assert.Equal(Enumerable.Range(0, 10), steps.Select(s => s.FrameIndices[1]).Distinct());
    }
}

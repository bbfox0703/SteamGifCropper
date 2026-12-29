using System;
using System.Collections.Generic;
using System.Linq;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

public class MorphTimelineTests
{
    private static int[] Clip(int frames, int delayCs) => Enumerable.Repeat(delayCs, frames).ToArray();

    private static bool IsMorph(MorphFrame f) => f.IndexA >= 0 && f.IndexB >= 0;
    private static int PreRollCs(List<MorphFrame> t) => t.TakeWhile(f => f.IndexB < 0).Sum(f => f.DelayCs);
    private static int MorphCs(List<MorphFrame> t) => t.Where(IsMorph).Sum(f => f.DelayCs);
    private static int TotalCs(List<MorphFrame> t) => t.Sum(f => f.DelayCs);

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(60)]
    public void Total_IsPreRollPlusAllOfB_AtAnyFps(int fps)
    {
        // A=10s, B=11s, pre-roll 4s, morph 6s.
        var t = MorphTimeline.Build(Clip(100, 10), Clip(110, 10), 4.0, 6.0, fps);
        Assert.Equal(400, PreRollCs(t));
        Assert.Equal(600, MorphCs(t));
        Assert.Equal(1500, TotalCs(t));
    }

    [Fact]
    public void Phases_CutLongFramesAtTheirBoundaries()
    {
        // Two 5s frames each: the pre-roll uses 2s of A's first; the morph ends 3s into B's first.
        var t = MorphTimeline.Build(Clip(2, 500), Clip(2, 500), 2.0, 3.0, 10);
        Assert.Equal(new MorphFrame(0, MorphFrame.None, 200), t[0]);
        Assert.Equal(new MorphFrame(MorphFrame.None, 0, 200), t[^2]);
        Assert.Equal(new MorphFrame(MorphFrame.None, 1, 500), t[^1]);
        Assert.Equal(1200, TotalCs(t));
    }

    [Fact]
    public void PreRoll_LongerThanA_HoldsItsLastFrame()
    {
        var t = MorphTimeline.Build(Clip(10, 10), Clip(50, 10), 2.0, 1.0, 20);
        Assert.Equal(200, PreRollCs(t));
        Assert.Equal(9, t.First(IsMorph).IndexA);
        Assert.Equal(700, TotalCs(t));
    }

    [Fact]
    public void StillImages_GetARealPreRollMorphAndHold()
    {
        var t = MorphTimeline.Build(Clip(1, 0), Clip(1, 0), 2.0, 3.0, 20);
        Assert.Equal(200, PreRollCs(t));
        Assert.Equal(300, MorphCs(t));
        Assert.Equal(100, t[^1].DelayCs);
        Assert.All(t, f => Assert.True(f.DelayCs > 0));
    }

    [Fact]
    public void Morph_ShowsTheFrameOnScreen_AndEndsAtFullProgress()
    {
        // At 0.05s into a 10cs frame that frame is still showing.
        var t = MorphTimeline.Build(Clip(20, 10), Clip(20, 10), 0.5, 1.0, 20).Where(IsMorph).ToList();
        Assert.Equal(new[] { 0, 0, 1, 1, 2 }, t.Take(5).Select(f => f.IndexB));
        Assert.Equal(new[] { 5, 5, 6, 6, 7 }, t.Take(5).Select(f => f.IndexA));
        Assert.Equal(0.0, t[0].Progress);
        Assert.Equal(1.0, t[^1].Progress);
    }

    [Fact]
    public void Morph_LongerThanB_IsClampedToB()
    {
        var t = MorphTimeline.Build(Clip(100, 10), Clip(30, 10), 4.0, 20.0, 20);
        Assert.Equal(300, MorphCs(t));
        Assert.Equal(700, TotalCs(t));
    }

    [Fact]
    public void NegativePreRoll_IsTreatedAsZero()
    {
        var t = MorphTimeline.Build(Clip(100, 10), Clip(110, 10), -5.0, 6.0, 20);
        Assert.True(IsMorph(t[0]));
        Assert.Equal(1100, TotalCs(t));
    }

    [Fact]
    public void Slivers_AreGivenToTheFrameBefore()
    {
        // A 1cs remainder would be played at 10cs, so it must not become a frame of its own.
        var t = MorphTimeline.Build(Clip(20, 4), Clip(20, 7), 0.13, 0.2, 10);
        Assert.Equal(13, PreRollCs(t));
        Assert.Equal(13 + 140, TotalCs(t));
        Assert.All(t, f => Assert.True(f.DelayCs >= GifTiming.MinDelayCs));
    }

    [Fact]
    public void UnevenDelays_BContinuesWhereTheMorphLeftIt()
    {
        var t = MorphTimeline.Build(new[] { 3, 50, 7 }, new[] { 5, 40, 5, 30 }, 0.2, 0.4, 10);
        const int None = MorphFrame.None;
        Assert.Equal(new[]
        {
            (0, None, 3), (1, None, 17),                        // A alone for 20 cs
            (1, 0, 10), (1, 1, 10), (1, 1, 10), (1, 1, 10),     // A and B both keep playing
            (None, 1, 5), (None, 2, 5), (None, 3, 30),          // 5 cs of B's second frame are left
        }, t.Select(f => (f.IndexA, f.IndexB, f.DelayCs)));
        Assert.Equal(new[] { 0.0, 0.1, 0.2, 0.3 }, t.Where(IsMorph).Select(f => f.ElapsedSeconds));
    }
}

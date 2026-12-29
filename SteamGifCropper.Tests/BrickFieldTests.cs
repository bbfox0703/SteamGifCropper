using System;
using System.Linq;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

public class BrickFieldTests
{
    private static BrickParams Params(BrickDirection dir = BrickDirection.Down, int pieces = 10) => new BrickParams
    {
        Pieces = pieces,
        Direction = dir,
        TotalHeightM = 5.0,
        Gravity = 9.8,
        Weight = 1.0,
        Hardness = 0.5,
    };

    [Fact]
    public void Planks_AtEnd_AllLandedAtTheirSlot()
    {
        var planks = BrickField.Planks(1.0, Params(), 400);
        Assert.Equal(10, planks.Length);
        foreach (var pl in planks)
        {
            Assert.True(pl.Started);
            Assert.Equal(pl.SliceStart, pl.CurrentPos); // at rest -> full B
        }
    }

    [Fact]
    public void Planks_SlicesTileTheAxis()
    {
        int L = 400;
        var planks = BrickField.Planks(1.0, Params(pieces: 7), L);
        Assert.Equal(L, planks.Sum(p => p.SliceLen));
        Assert.Equal(0, planks.Min(p => p.SliceStart));
        Assert.Equal(L, planks.Max(p => p.SliceStart + p.SliceLen));
    }

    [Fact]
    public void Planks_AtStart_FirstIsFallingOffScreen_RestNotStarted()
    {
        var planks = BrickField.Planks(0.0, Params(), 400);
        Assert.True(planks[0].Started);
        Assert.True(planks[0].CurrentPos < 0); // Down starts just above the top edge
        Assert.False(planks[9].Started);
    }

    [Fact]
    public void Planks_DropOrderStaggered_MoreStartedOverTime()
    {
        int early = BrickField.Planks(0.1, Params(), 400).Count(p => p.Started);
        int late = BrickField.Planks(0.6, Params(), 400).Count(p => p.Started);
        Assert.True(late > early);
    }

    [Fact]
    public void Direction_DeterminesWhichSliceDropsFirst()
    {
        // Down stacks from the bottom: drop order 0 fills the bottom slice (largest SliceStart).
        var down = BrickField.Planks(1.0, Params(BrickDirection.Down), 400);
        Assert.Equal(down.Max(p => p.SliceStart), down[0].SliceStart);
        // Up stacks from the top: drop order 0 fills the top slice (SliceStart 0).
        var up = BrickField.Planks(1.0, Params(BrickDirection.Up), 400);
        Assert.Equal(0, up[0].SliceStart);
    }

    [Fact]
    public void Planks_MorePiecesThanPixels_StillTileTheAxis()
    {
        var planks = BrickField.Planks(1.0, Params(pieces: 30), 12);
        Assert.Equal(Enumerable.Range(0, 12), planks.Select(p => p.SliceStart).Order());
        Assert.All(planks, p => Assert.Equal(1, p.SliceLen));
    }

    [Fact]
    public void IsVertical_MatchesDirection()
    {
        Assert.True(BrickField.IsVertical(BrickDirection.Down));
        Assert.True(BrickField.IsVertical(BrickDirection.Up));
        Assert.False(BrickField.IsVertical(BrickDirection.Left));
        Assert.False(BrickField.IsVertical(BrickDirection.Right));
    }

    // One plank as long as the 100 px canvas lands at t = 0.9; halfway through the fall it has covered a quarter.
    [Theory]
    [InlineData(BrickDirection.Down, -100, -75)]
    [InlineData(BrickDirection.Right, -100, -75)]
    [InlineData(BrickDirection.Up, 100, 75)]
    [InlineData(BrickDirection.Left, 100, 75)]
    public void Plank_AcceleratesInFromTheOppositeEdge(BrickDirection direction, int start, int halfway)
    {
        int PositionAt(double t) => BrickField.Planks(t, Params(direction, 1), 100)[0].CurrentPos;
        Assert.Equal(start, PositionAt(0.0));
        Assert.Equal(halfway, PositionAt(0.45));
        Assert.Equal(0, PositionAt(0.9));
    }

    /// <summary>Distances of a plank from its slot after it first touched it (sampled every 1/1000 of the morph).</summary>
    private static int[] Rebound(BrickParams p, int plank) => Enumerable.Range(0, 1001)
        .Select(i => BrickField.Planks(i / 1000.0, p, 400)[plank])
        .SkipWhile(b => b.CurrentPos != b.SliceStart)
        .Select(b => b.SliceStart - b.CurrentPos).ToArray();

    [Theory]
    [InlineData(BrickDirection.Down, 1)]
    [InlineData(BrickDirection.Up, -1)]
    public void Bounce_LiftsThePlankOffTheStack_AndNeverIntoIt(BrickDirection direction, int away)
    {
        int[] gap = Rebound(Params(direction, 5), 0).Select(g => g * away).ToArray();
        Assert.True(gap.Max() > 0, "no bounce");
        Assert.True(gap.Min() >= 0, "sank into the stack");
        Assert.Equal(0, gap[^1]);
    }

    [Fact]
    public void Bounce_FollowsHardnessWeightAndGravity()
    {
        BrickParams With(double hardness, double weight, double gravity)
        {
            var p = Params(pieces: 5);
            (p.Hardness, p.Weight, p.Gravity) = (hardness, weight, gravity);
            return p;
        }

        int normal = Rebound(With(0.5, 1, 9.8), 0).Sum();
        Assert.True(Rebound(With(1.0, 1, 9.8), 0).Sum() > normal);
        Assert.True(Rebound(With(0.5, 10, 9.8), 0).Sum() < normal);
        Assert.True(Rebound(With(0.5, 1, 1.6), 0).Sum() < normal);
        Assert.All(Rebound(With(0.0, 1, 9.8), 0), g => Assert.Equal(0, g));
        Assert.All(Rebound(With(1.0, 1, 9.8), 4), g => Assert.Equal(0, g)); // the last one closes the picture at once
    }
}

using System;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

public class SpotlightFieldTests
{
    private static SpotlightParams Params() => new SpotlightParams
    {
        Radius = 80,
        Speed = 400,
        ExpandSeconds = 1.0,
        Soft = 6,
        Seed = 5,
    };

    [Fact]
    public void Bounce_StaysWithinRange()
    {
        for (double t = 0; t <= 10.0; t += 0.13)
        {
            double p = SpotlightField.Bounce(0.3, 250.0, t, 20.0, 180.0);
            Assert.InRange(p, 20.0, 180.0);
        }
    }

    [Fact]
    public void Center_StaysInsideCanvasBounds()
    {
        var p = Params();
        double r = SpotlightField.ClampRadius(p.Radius, 400, 300);
        for (double t = 0; t <= 1.0001; t += 0.05)
        {
            var (cx, cy) = SpotlightField.Center(t, 3.0, 400, 300, p);
            Assert.InRange(cx, r - 1e-6, 400 - r + 1e-6);
            Assert.InRange(cy, r - 1e-6, 300 - r + 1e-6);
        }
    }

    [Fact]
    public void Center_FrozenDuringExpandPhase()
    {
        var p = Params();
        double morph = 3.0;
        double expandFrac = SpotlightField.ExpandFrac(p.ExpandSeconds, morph);
        var atStart = SpotlightField.Center(expandFrac, morph, 400, 300, p);
        var later = SpotlightField.Center(1.0, morph, 400, 300, p);
        Assert.Equal(atStart.Cx, later.Cx, 6);
        Assert.Equal(atStart.Cy, later.Cy, 6);
    }

    [Fact]
    public void RadiusAt_GrowsToCoverWholeCanvasByEnd()
    {
        var p = Params();
        double morph = 3.0;
        double diag = Math.Sqrt(400.0 * 400.0 + 300.0 * 300.0);
        Assert.Equal(diag, SpotlightField.RadiusAt(1.0, morph, 400, 300, p), 3);
        // During the moving phase the radius is just the spotlight size.
        Assert.Equal(SpotlightField.ClampRadius(p.Radius, 400, 300),
            SpotlightField.RadiusAt(0.1, morph, 400, 300, p), 6);
    }

    [Fact]
    public void Coverage_FullInside_ZeroOutside()
    {
        Assert.Equal(1.0, SpotlightField.Coverage(100, 100, 100, 100, 40, 6), 6); // centre
        Assert.Equal(0.0, SpotlightField.Coverage(200, 200, 100, 100, 40, 6), 6); // far outside
    }

    [Fact]
    public void Coverage_AtEnd_IsFullEverywhere()
    {
        var p = Params();
        double morph = 3.0;
        var (cx, cy) = SpotlightField.Center(1.0, morph, 400, 300, p);
        double r = SpotlightField.RadiusAt(1.0, morph, 400, 300, p);
        // Every canvas corner is inside the final (diagonal) radius -> fully B.
        Assert.Equal(1.0, SpotlightField.Coverage(0, 0, cx, cy, r, p.Soft), 6);
        Assert.Equal(1.0, SpotlightField.Coverage(399, 299, cx, cy, r, p.Soft), 6);
    }

    [Theory]
    [InlineData(100, 0.0, 60)]
    [InlineData(100, 1.0, 160)]
    [InlineData(100, 1.2, 180)]
    [InlineData(100, 2.0, 100)]     // back from the far wall
    [InlineData(-100, 1.0, 80)]     // back from the near wall
    [InlineData(100, 3.2, 60)]      // one full round trip
    public void Bounce_ReflectsAtBothWalls(double velocity, double seconds, double expected) =>
        Assert.Equal(expected, SpotlightField.Bounce(0.25, velocity, seconds, 20, 180), 6);

    [Theory]
    [InlineData(80, 100, 50, 24)]
    [InlineData(80, 2, 300, 1)]     // canvas narrower than any circle
    [InlineData(0, 100, 50, 1)]
    public void ClampRadius_FitsTheCanvas(double radius, int w, int h, double expected) =>
        Assert.Equal(expected, SpotlightField.ClampRadius(radius, w, h), 6);

    [Theory]
    [InlineData(1.0, 0.75)]     // the last of 4 seconds
    [InlineData(9.0, 0.0)]      // longer than the morph: expands all the way through
    [InlineData(0.0, 1.0)]
    public void ExpandFrac_IsWhereTheExpansionStarts(double expandSeconds, double expected) =>
        Assert.Equal(expected, SpotlightField.ExpandFrac(expandSeconds, 4.0), 6);

    [Fact]
    public void RadiusAt_ExpansionStartsFromTheMovingSize_AndNeverShrinks()
    {
        var p = Params();
        double[] radii = Enumerable.Range(0, 101).Select(i => SpotlightField.RadiusAt(i / 100.0, 4.0, 400, 300, p)).ToArray();
        Assert.Equal(80, radii[75], 6);
        Assert.InRange(radii[76], 80.0001, 85); // no jump
        Assert.Equal(500, radii[^1], 6);        // the diagonal of 400 x 300
        Assert.Equal(radii.OrderBy(r => r), radii);
    }

    [Theory]
    [InlineData(6, 37, 1.0)]
    [InlineData(6, 40, 0.5)]
    [InlineData(6, 43, 0.0)]
    [InlineData(0, 39.9, 1.0)]  // no feather: a hard edge
    [InlineData(0, 40.1, 0.0)]
    public void Coverage_FeathersTheRim(double soft, double distance, double expected) =>
        Assert.Equal(expected, SpotlightField.Coverage(100 + distance, 100, 100, 100, 40, soft), 6);
}

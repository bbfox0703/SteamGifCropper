using System;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

public class RainFieldTests
{
    [Fact]
    public void DropCount_ScalesWithAmount_AndClamps()
    {
        int low = RainField.DropCount(20, 766, 400);
        int high = RainField.DropCount(80, 766, 400);
        Assert.True(high > low);
        Assert.Equal(0, RainField.DropCount(0, 766, 400));
        // Negative / over-100 amounts are clamped (no exception, same as 0 / 100).
        Assert.Equal(RainField.DropCount(0, 766, 400), RainField.DropCount(-50, 766, 400));
        Assert.Equal(RainField.DropCount(100, 766, 400), RainField.DropCount(150, 766, 400));
    }

    [Fact]
    public void Streaks_ReturnsRequestedCount()
    {
        var p = new RainParams { Count = 50, FallSpeed = 400, WindX = 0, StreakLength = 20, Seed = 123 };
        var streaks = RainField.Streaks(0.0, 766, 400, p);
        Assert.Equal(50, streaks.Length);
    }

    [Fact]
    public void Streaks_TailTrailsBehindVelocity()
    {
        // Wind to the right + gravity: the tail is up and to the LEFT of the head (X1<X0, Y1<Y0).
        var right = new RainParams { Count = 40, FallSpeed = 400, WindX = 200, StreakLength = 24, Seed = 7 };
        foreach (var s in RainField.Streaks(0.0, 766, 400, right))
        {
            Assert.True(s.X1 <= s.X0 + 1e-9);
            Assert.True(s.Y1 <= s.Y0 + 1e-9);
        }

        // Wind to the left: the tail is to the RIGHT of the head (X1>X0).
        var left = new RainParams { Count = 40, FallSpeed = 400, WindX = -200, StreakLength = 24, Seed = 7 };
        foreach (var s in RainField.Streaks(0.0, 766, 400, left))
        {
            Assert.True(s.X1 >= s.X0 - 1e-9);
        }
    }

    [Fact]
    public void ToParams_WindDirectionSetsSign()
    {
        Assert.True(new RainSettings { WindDirection = RainWindDirection.Left, WindStrength = 150 }.ToParams(766, 400).WindX < 0);
        Assert.True(new RainSettings { WindDirection = RainWindDirection.Right, WindStrength = 150 }.ToParams(766, 400).WindX > 0);
        Assert.Equal(0.0, new RainSettings { WindDirection = RainWindDirection.None, WindStrength = 150 }.ToParams(766, 400).WindX, 6);
    }

    [Fact]
    public void FadeAlpha_FullInsideWindow_ZeroOutside()
    {
        Assert.Equal(1.0, RainField.FadeAlpha(2.0, 6.0, false, 1.0), 6);
        Assert.Equal(0.0, RainField.FadeAlpha(-0.1, 6.0, false, 1.0), 6);
        Assert.Equal(0.0, RainField.FadeAlpha(6.1, 6.0, false, 1.0), 6);
    }

    [Fact]
    public void FadeAlpha_RampsToZeroOverFadeWindow()
    {
        // 6s window, 2s fade-out -> full until t=4, half at t=5, zero at t=6.
        Assert.Equal(1.0, RainField.FadeAlpha(3.9, 6.0, true, 2.0), 6);
        Assert.Equal(0.5, RainField.FadeAlpha(5.0, 6.0, true, 2.0), 6);
        Assert.Equal(0.0, RainField.FadeAlpha(6.0, 6.0, true, 2.0), 6);
        Assert.False(RainField.AnyRainActive(6.0, 6.0, true, 2.0));
        Assert.True(RainField.AnyRainActive(3.0, 6.0, true, 2.0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1200)]
    [InlineData(-1200)]
    public void Streaks_OnlyWrapOnceFullyOffCanvas(double windX)
    {
        const int w = 200, h = 100;
        const double dt = 0.001;
        var p = new RainParams { Count = 100, FallSpeed = 300, WindX = windX, StreakLength = 80, Seed = 5 };
        int wraps = 0;
        for (int i = 0; i < 1000; i++)
        {
            var before = RainField.Streaks(i * dt, w, h, p);
            var after = RainField.Streaks((i + 1) * dt, w, h, p);
            for (int d = 0; d < before.Length; d++)
            {
                if (Math.Abs(after[d].X0 - before[d].X0) < 5 && Math.Abs(after[d].Y0 - before[d].Y0) < 5) continue;
                wraps++;
                foreach (var s in new[] { before[d], after[d] })
                {
                    bool offCanvas = Math.Max(s.X0, s.X1) < 3 || Math.Min(s.X0, s.X1) > w - 3
                        || Math.Max(s.Y0, s.Y1) < 3 || Math.Min(s.Y0, s.Y1) > h - 3;
                    Assert.True(offCanvas, $"streak {d} jumped while visible: ({s.X0:F1},{s.Y0:F1})-({s.X1:F1},{s.Y1:F1})");
                }
            }
        }
        Assert.True(wraps > 0);
    }

    [Theory]
    [InlineData(50, 766, 400, 306)]
    [InlineData(100, 20, 20, 40)]       // still visible on a small picture
    [InlineData(100, 4000, 4000, 1500)] // still fast on a huge one
    public void DropCount_IsLimitedByTheCanvas(double amount, int w, int h, int expected) =>
        Assert.Equal(expected, RainField.DropCount(amount, w, h));

    [Fact]
    public void FadeAlpha_LongerThanTheWindow_FadesOverAllOfIt()
    {
        Assert.Equal(1.0, RainField.FadeAlpha(0.0, 2.0, true, 10.0), 6);
        Assert.Equal(0.5, RainField.FadeAlpha(1.0, 2.0, true, 10.0), 6);
        Assert.Equal(0.0, RainField.FadeAlpha(2.0, 2.0, true, 10.0), 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-100)]
    public void Streaks_FallDownwindAlongTheirOwnSlant(double windX)
    {
        var p = new RainParams { Count = 30, FallSpeed = 400, WindX = windX, StreakLength = 20, Seed = 3 };
        var before = RainField.Streaks(1.0, 200, 100, p);
        var after = RainField.Streaks(1.001, 200, 100, p);
        for (int i = 0; i < before.Length; i++)
        {
            var s = before[i];
            Assert.InRange(Math.Sqrt(Math.Pow(s.X0 - s.X1, 2) + Math.Pow(s.Y0 - s.Y1, 2)), 14, 26); // 20 px +/- 30%
            Assert.Equal(windX / 400, (s.X0 - s.X1) / (s.Y0 - s.Y1), 6);

            double dx = after[i].X0 - s.X0, dy = after[i].Y0 - s.Y0;
            if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5) continue; // wrapped to the other side
            Assert.InRange(dy, 0.28, 0.52); // 400 px/s +/- 30% for 1 ms
            Assert.Equal(windX / 400, dx / dy, 6);
        }
    }
}

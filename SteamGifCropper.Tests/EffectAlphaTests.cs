using System;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Per-pixel renderers on pictures with transparent areas, and which way they move the pixels.</summary>
public class EffectAlphaTests
{
    private const int W = 40, H = 30;

    private static MagickImage Solid(MagickColor color)
    {
        var image = new MagickImage(color, W, H);
        image.Alpha(AlphaAction.Set); // as the engine's loader does
        return image;
    }

    /// <summary>`color` on the left half; the right half is transparent.</summary>
    private static MagickImage LeftHalf(MagickColor color)
    {
        var image = new MagickImage(MagickColors.Transparent, W, H);
        using var half = new MagickImage(color, W / 2, H);
        image.Composite(half, 0, 0, CompositeOperator.Copy);
        return image;
    }

    /// <summary>Visible pixels must all be white: no darkening from hidden black.</summary>
    private static void AssertVisiblePixelsAreWhite(IMagickImage<byte> image)
    {
        int visible = 0;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                var p = GifTestHelper.PixelAt(image, x, y);
                if (p.A < 8) continue; // too faint for 8-bit colour to be meaningful
                visible++;
                Assert.True(p.R > 245 && p.G > 245 && p.B > 245, $"({x},{y}) is {p}");
            }
        }
        Assert.True(visible > 0);
    }

    [Fact]
    public void Displacement_DoesNotDarkenEdges()
    {
        using var source = LeftHalf(MagickColors.White);

        using var ripple = RippleRenderer.RenderFrame(source, 0.2, new[] { new RippleDrop(W / 2, H / 2, 0, 1) },
            new RippleMedium { WaveSpeed = 100, Wavelength = 20, SpatialDamping = 0.01, TimeDamping = 0.5, Strength = 5, Threshold = 0.02 });
        AssertVisiblePixelsAreWhite(ripple);

        using var wind = WindRenderer.RenderFrame(source, 0.5, new[] { new WindGust(0, 1, 1) },
            new WindMedium { DirX = 1, Wavelength = 20, WaveSpeed = 50, Strength = 3, BendRatio = 0.4 });
        AssertVisiblePixelsAreWhite(wind);

        using var water = WaterRenderer.RenderFrame(source, source, 0.8, 1.3,
            new WaterParams { RefractionStrength = 4, SurfaceWobble = 6, BubbleSize = 6, Layers = 2, Seed = 3, BubbleR = 255, BubbleG = 255, BubbleB = 255 }, 0.6);
        AssertVisiblePixelsAreWhite(water);
    }

    [Fact]
    public void Dissolves_IntoTransparency_DoNotDarken()
    {
        using var a = Solid(MagickColors.White);
        using var b = Solid(MagickColors.Transparent);
        var settings = new MorphSettings { Divisions = 4, RainIntensity = 12, SpreadRadius = 15 };

        using var drops = RaindropRevealRenderer.RenderFrame(a, b, 0.5, RaindropRevealField.BuildDrops(settings, W, H), 6);
        AssertVisiblePixelsAreWhite(drops);

        using var spot = SpotlightRenderer.RenderFrame(a, b, 0.5, 2, new SpotlightParams { Radius = 8, Speed = 50, ExpandSeconds = 0.5, Soft = 6 });
        AssertVisiblePixelsAreWhite(spot);

        using var jigsaw = JigsawRenderer.RenderFrame(a, b, 0.5, TileFlipGeometry.ComputeGrid(W, H, 4), settings); // white lines
        AssertVisiblePixelsAreWhite(jigsaw);
    }

    [Fact]
    public void Rain_OverTransparency_KeepsItsPaleColour()
    {
        using var source = Solid(MagickColors.Transparent);
        using var result = RainRenderer.RenderFrame(source, new[] { new RainStreak(10, 20, 10, 5) }, 1.0);
        var p = GifTestHelper.PixelAt(result, 10, 10);
        Assert.InRange(p.A, 130, 150);
        Assert.True(p.R > 230 && p.G > 235 && p.B > 245, $"rain is {p}");
        Assert.Equal(0, GifTestHelper.PixelAt(result, 30, 10).A);
    }

    [Fact]
    public void Rain_OverOpaquePixels_IsAPlainBlend()
    {
        using var source = Solid(MagickColors.Black);
        using var result = RainRenderer.RenderFrame(source, new[] { new RainStreak(10, 20, 10, 5) }, 1.0);
        Assert.Equal((129, 132, 138, 255), GifTestHelper.PixelAt(result, 10, 10));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    public void Wind_BendsThePictureDownwind(double dirX, bool movesRight)
    {
        using var source = new MagickImage(MagickColors.Black, W, H);
        using var white = new MagickImage(MagickColors.White, W / 2, H);
        source.Composite(white, 0, 0, CompositeOperator.Copy); // edge at x = 20

        // Only the steady lean: the rolling wave is too long to matter at the gust's peak (phase = 0).
        var medium = new WindMedium { DirX = dirX, Wavelength = 1e6, WaveSpeed = 0, Strength = 8, BendRatio = 1 };
        using var result = WindRenderer.RenderFrame(source, 0.5, new[] { new WindGust(0, 1, 1) }, medium);

        if (movesRight) GifTestHelper.AssertColor((255, 255, 255), result, W / 2 + 3, H / 2);
        else GifTestHelper.AssertColor((0, 0, 0), result, W / 2 - 4, H / 2);
    }

    [Theory]
    [InlineData(BrickDirection.Down)]
    [InlineData(BrickDirection.Up)]
    [InlineData(BrickDirection.Left)]
    [InlineData(BrickDirection.Right)]
    public void Brick_FinalFrame_IsExactlyB_EvenWhereBIsTransparent(BrickDirection direction)
    {
        using var a = Solid(MagickColors.Red);
        using var b = LeftHalf(MagickColors.Blue);
        // More planks than pixels must work too.
        var p = new BrickParams { Pieces = 60, Direction = direction, TotalHeightM = 5, Gravity = 9.8, Weight = 1, Hardness = 0.5 };
        using var result = BrickRenderer.RenderFrame(a, b, 1.0, p);
        Assert.Equal((0, 0, 255, 255), GifTestHelper.PixelAt(result, 5, 5));
        Assert.Equal(0, GifTestHelper.PixelAt(result, W - 1, 0).A);
        Assert.Equal(0, GifTestHelper.PixelAt(result, W - 1, H - 1).A);
    }
}

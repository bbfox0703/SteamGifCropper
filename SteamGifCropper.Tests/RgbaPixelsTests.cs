using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>The pixel arithmetic every per-pixel effect is built on.</summary>
public class RgbaPixelsTests
{
    private static byte[] Sample(byte[] source, int w, int h, double x, double y)
    {
        var result = new byte[4];
        RgbaPixels.SampleBilinear(source, w, h, x, y, result, 0);
        return result;
    }

    [Theory]
    [InlineData(1, 0, 100)]
    [InlineData(0.25, 0, 25)]
    [InlineData(0, 0.75, 150)]
    [InlineData(0.5, 0.5, 85)]
    [InlineData(-3, 0.5, 100)]  // outside: the nearest edge, not a hole
    [InlineData(9, 9, 40)]
    public void SampleBilinear_MixesTheFourNeighbours(double x, double y, int expected)
    {
        byte[] source = { 0, 0, 0, 255, 100, 100, 100, 255, 200, 200, 200, 255, 40, 40, 40, 255 };
        byte v = (byte)expected;
        Assert.Equal(new byte[] { v, v, v, 255 }, Sample(source, 2, 2, x, y));
    }

    [Fact]
    public void SampleBilinear_TransparentNeighbour_FadesWithoutChangingTheColour()
    {
        byte[] source = { 250, 80, 10, 255, 0, 0, 0, 0 };
        Assert.Equal(new byte[] { 250, 80, 10, 191 }, Sample(source, 2, 1, 0.25, 0)); // 255 * 0.75
        Assert.Equal(0, Sample(new byte[8], 2, 1, 0.5, 0)[3]);
    }

    [Theory]
    [InlineData(0, 100, 200)]
    [InlineData(0.25, 125, 150)]
    [InlineData(1, 200, 0)]
    public void Dissolve_GoesFromAToB_AlsoInPlace(double coverage, int red, int green)
    {
        byte[] a = { 100, 200, 0, 255 }, b = { 200, 0, 0, 255 }, expected = { (byte)red, (byte)green, 0, 255 };
        RgbaPixels.Dissolve(a, 0, b, 0, coverage, b, 0); // as the water renderer uses it
        Assert.Equal(expected, b);
    }

    [Fact]
    public void Dissolve_IntoATransparentPixel_KeepsTheColour()
    {
        byte[] a = { 250, 80, 10, 255 }, b = { 0, 0, 0, 0 }, result = new byte[4];
        RgbaPixels.Dissolve(a, 0, b, 0, 0.75, result, 0);
        Assert.Equal(new byte[] { 250, 80, 10, 64 }, result);
        RgbaPixels.Dissolve(b, 0, b, 0, 0.5, result, 0);
        Assert.Equal(0, result[3]);
    }

    [Theory]
    [InlineData(255, 0.0, 0, 255)]
    [InlineData(255, -1.0, 0, 255)]
    [InlineData(255, 0.5, 100, 255)]
    [InlineData(255, 3.0, 200, 255)]   // more than opaque is opaque
    [InlineData(0, 0.4, 200, 102)]     // the hidden black does not tint the paint
    [InlineData(51, 0.5, 167, 153)]    // 0.5 paint over 0.5 * 0.2 black
    public void PaintOver_IsSourceOver(int alpha, double opacity, int expectedColour, int expectedAlpha)
    {
        byte[] pixel = { 0, 0, 0, (byte)alpha };
        RgbaPixels.PaintOver(pixel, 0, opacity, 200, 200, 200);
        byte c = (byte)expectedColour;
        Assert.Equal(new byte[] { c, c, c, (byte)expectedAlpha }, pixel);
    }

    [Fact]
    public void ReadAndToImage_RoundTripEveryPixel()
    {
        byte[] pixels = { 1, 2, 3, 255, 40, 50, 60, 128, 70, 80, 90, 1, 9, 8, 7, 0, 255, 0, 0, 255, 0, 0, 255, 254 };
        using var image = RgbaPixels.ToImage(pixels, 3, 2);
        Assert.Equal((3u, 2u), (image.Width, image.Height));
        Assert.Equal(pixels, RgbaPixels.Read(image));
    }

    [Fact]
    public void Read_ImageWithoutAlpha_IsOpaque()
    {
        using var image = new MagickImage(MagickColors.Red, 2, 1);
        image.Alpha(AlphaAction.Off);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 0, 0, 255 }, RgbaPixels.Read(image));
    }
}

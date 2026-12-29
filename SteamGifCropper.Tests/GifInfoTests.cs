using System;
using System.IO;
using System.Linq;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

public class GifInfoTests
{
    [Theory]
    [InlineData(new[] { 3, 7 }, 10, 20.0)]        // average rate
    [InlineData(new[] { 0, 0, 0 }, 30, 10.0)]     // no delay is played at 10 cs
    [InlineData(new[] { 0 }, 10, 10.0)]           // still: no division by zero
    public void Read_ReportsTheLengthAsPlayed(int[] delays, int durationCs, double fps)
    {
        using var dir = new TempDir();
        string path = GifTestHelper.CreateColorGif(dir.File("in.gif"), 6, 4,
            delays.Select((d, i) => (new MagickColor((byte)(80 * i), 0, 0), d)).ToArray());

        var info = GifInfo.Read(path);

        Assert.Equal((delays.Length, (long)durationCs, fps), (info.Frames, info.DurationCs, info.Fps));
    }

    [Fact]
    public void Read_RefusesOtherFormats()
    {
        using var dir = new TempDir();
        string path = dir.File("photo.gif");
        using (var image = new MagickImage(MagickColors.Red, 2, 2)) image.Write(path, MagickFormat.Png);
        Assert.Throws<InvalidOperationException>(() => GifInfo.Read(path));
    }
}

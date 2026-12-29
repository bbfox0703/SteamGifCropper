using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

public class ResizeEngineTests
{
    private static string CreateSource(TempDir dir) =>
        GifTestHelper.CreateColorGif(dir.File("in.gif"), 40, 30, GifTestHelper.Ramp(3, 10));

    // FFmpeg is optional, so size, speed and frame rate must be right with or without it.
    [Theory]
    [InlineData(20, 6)]
    [InlineData(10, 3)]
    [InlineData(50, 15)]
    public void ExactSizeAndNewRate_AtTheSameSpeed(int fps, int expectedFrames)
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");

        UiTestHost.Run(ui => GifProcessor.ResizeAndRefps(ui.Form, input, output, 20, 40, fps));

        using var result = GifTestHelper.Load(output);
        Assert.Equal((20u, 40u), (result[0].Width, result[0].Height));
        Assert.Equal(expectedFrames, result.Count);
        Assert.Equal(0.3, GifTestHelper.DurationSeconds(result), 2);
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length); // no temp file left
    }

    [Fact]
    public void OutputMayBeTheInput()
    {
        using var dir = new TempDir();
        string path = CreateSource(dir);
        UiTestHost.Run(ui => GifProcessor.ResizeAndRefps(ui.Form, path, path, 20, 15, 10));
        using var result = GifTestHelper.Load(path);
        Assert.Equal((20u, 15u, 3), (result[0].Width, result[0].Height, result.Count));
    }

    [Fact]
    public void Cancelled_LeavesTheExistingOutputAlone()
    {
        using var dir = new TempDir();
        string input = CreateSource(dir), output = dir.File("out.gif");
        File.WriteAllText(output, "old");
        UiTestHost.Run(ui => Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GifProcessor.ResizeAndRefps(ui.Form, input, output, 20, 15, 10, new CancellationToken(true))));
        Assert.Equal("old", File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }
}

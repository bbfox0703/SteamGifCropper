using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Operations that run the real FFmpeg. Skipped when ffmpeg/ffprobe are not on PATH.</summary>
public class FfmpegEngineTests
{
    private static readonly Lazy<bool> Available = new(() => TryRun("ffmpeg", "-version") && TryRun("ffprobe", "-version"));

    public FfmpegEngineTests() => Assert.SkipUnless(Available.Value, "FFmpeg is not installed");

    private static bool TryRun(string exe, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string CreateVideo(TempDir dir, int seconds)
    {
        string path = dir.File("in.mp4");
        Assert.True(TryRun("ffmpeg", "-y", "-f", "lavfi", "-i", $"testsrc=size=64x48:rate=20:duration={seconds}", "-pix_fmt", "yuv420p", path));
        return path;
    }

    [Theory]
    [InlineData(0, 0, 3.0)]   // no duration: to the end of the clip
    [InlineData(1, 1, 1.0)]
    [InlineData(2, 5, 1.0)]   // runs past the end: stops there
    public void ConvertMp4ToGif_ConvertsTheRequestedSegment(int start, int duration, double expectedSeconds)
    {
        using var dir = new TempDir();
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConvertMp4ToGif(ui.Form, CreateVideo(dir, 3), output, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(duration));
            ui.AssertNoErrors();
            Assert.Single(ui.Messages);
            Assert.True(ui.Form.Enabled);
        });
        using var result = GifTestHelper.Load(output);
        Assert.Equal(64u, result[0].Width);
        Assert.InRange(GifTestHelper.DurationSeconds(result), expectedSeconds - 0.15, expectedSeconds + 0.15);
    }

    [Fact]
    public void ConvertMp4ToGif_StartPastTheEnd_IsRefused()
    {
        using var dir = new TempDir();
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConvertMp4ToGif(ui.Form, CreateVideo(dir, 1), output, TimeSpan.FromSeconds(5), TimeSpan.Zero);
            Assert.Equal(MessageBoxIcon.Error, Assert.Single(ui.Messages).Icon);
            Assert.True(ui.Form.Enabled);
        });
        Assert.False(File.Exists(output));
    }

    // The clip lasts 3 s because of its sound, but the picture ends after 1 s.
    [Fact]
    public void ConvertMp4ToGif_SegmentWithSoundOnly_IsReportedAndKeepsTheExistingFile()
    {
        using var dir = new TempDir();
        string input = dir.File("in.mp4"), output = dir.File("out.gif");
        Assert.True(TryRun("ffmpeg", "-y", "-f", "lavfi", "-i", "testsrc=size=64x48:rate=20:duration=1",
            "-f", "lavfi", "-i", "sine=duration=3", "-pix_fmt", "yuv420p", input));
        File.WriteAllText(output, "existing file");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConvertMp4ToGif(ui.Form, input, output, TimeSpan.FromSeconds(2), TimeSpan.Zero);
            var message = Assert.Single(ui.Messages);
            Assert.Equal((MessageBoxIcon.Error, Properties.Resources.Mp4ToGif_Error_NoPictures), (message.Icon, message.Text));
            Assert.True(ui.Form.Enabled);
        });
        Assert.Equal("existing file", File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void ConvertMp4ToGif_BrokenVideo_ReportsCorruptedInputAndSavesFfmpegsOutput()
    {
        using var dir = new TempDir();
        string input = dir.File("in.mp4");
        File.WriteAllText(input, "this is not a video");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ConvertMp4ToGif(ui.Form, input, dir.File("out.gif"), TimeSpan.Zero, TimeSpan.Zero);
            var message = Assert.Single(ui.Messages);
            Assert.Equal(MessageBoxIcon.Error, message.Icon);
            Assert.Contains(Properties.Resources.Mp4ToGif_Error_CorruptedInput, message.Text);
        });
        Assert.Contains("Invalid data found", File.ReadAllText(dir.File("ffmpeg_error.log")));
    }

    [Fact]
    public void ReverseGif_ReversesPicturesTogetherWithTheirDisplayTimes()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 32, 32,
            (MagickColors.Red, 10), (MagickColors.Lime, 50), (MagickColors.Blue, 100));
        string output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.ReverseGif(ui.Form, input, output);
            ui.AssertNoErrors();
            Assert.Single(ui.Messages);
        });

        using var result = GifTestHelper.Load(output);
        double Seconds(Func<(int R, int G, int B, int A), bool> color) =>
            GifTestHelper.DurationSeconds(result.Where(f => color(GifTestHelper.PixelAt(f, 16, 16))));
        Assert.True(GifTestHelper.PixelAt(result[0], 16, 16).B > 200, "starts on the last picture");
        Assert.InRange(Seconds(c => c.B > 200), 0.85, 1.15);
        Assert.InRange(Seconds(c => c.G > 200), 0.35, 0.65);
        Assert.InRange(Seconds(c => c.R > 200), 0.01, 0.25);
    }

    [Fact]
    public void Resize_KeepsLengthAndColours()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 40, 30, GifTestHelper.Ramp(10, 10));
        string output = dir.File("out.gif");
        UiTestHost.Run(ui => GifProcessor.ResizeAndRefps(ui.Form, input, output, 20, 24, 20));

        using var result = GifTestHelper.Load(output);
        Assert.Equal((20u, 24u), (result[0].Width, result[0].Height));
        Assert.InRange(GifTestHelper.DurationSeconds(result), 0.9, 1.1);
        GifTestHelper.AssertColor((240, 0, 0), result[^1], 10, 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]  // while FFmpeg is still starting up
    [InlineData(200)]
    public void Resize_Cancelled_StopsAndLeavesNothingBehind(int afterMilliseconds)
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        Assert.True(TryRun("ffmpeg", "-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=20:duration=5", input));
        File.WriteAllText(output, "existing file");
        UiTestHost.Run(async ui =>
        {
            using var cancellation = new CancellationTokenSource(afterMilliseconds);
            // Far more work than can finish before the cancellation is noticed.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GifProcessor.ResizeAndRefps(ui.Form, input, output, 2000, 1500, 50, cancellation.Token));
            await Task.Yield(); // let the posted status update run
            Assert.Equal(Properties.Resources.Status_Ready, ui.Form.lblStatus.Text);
        });
        Assert.Equal("existing file", File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }
}

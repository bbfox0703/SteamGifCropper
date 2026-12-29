using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>"Split GIF" as the button runs it, with the gifsicle and auto-fit options, and the Steam byte patch.</summary>
public class SplitFlowTests
{
    private const int Height = 60;

    // Three frames of grey noise: 256 colours and practically incompressible, about 10 KB per part and frame.
    private static string CreateNoise(TempDir dir)
    {
        var random = new Random(1);
        using var clip = new MagickImageCollection();
        foreach (uint delay in new uint[] { 7, 13, 20 })
        {
            var pixels = new byte[766 * Height];
            random.NextBytes(pixels);
            clip.Add(new MagickImage(pixels, new PixelReadSettings(766, Height, StorageType.Char, "I")) { AnimationDelay = delay });
        }
        string path = dir.File("in.gif");
        clip.Write(path);
        return path;
    }

    private static void Split(string input, Action<GifToolMainForm> configure) => UiTestHost.Run(async ui =>
    {
        configure(ui.Form);
        await GifProcessor.StartProcessing(ui.Form, input);
        Assert.Equal(MessageBoxIcon.Information, Assert.Single(ui.Messages).Icon);
    });

    private static string[] Parts(TempDir dir) => Enumerable.Range(1, 5).Select(i => dir.File($"in_Part{i}.gif")).ToArray();

    private static int ColorCount(string part)
    {
        using var frames = GifTestHelper.LoadSteamPart(part);
        using var first = (MagickImage)frames[0].Clone();
        return first.Histogram().Count(c => c.Key.A == 255);
    }

    private static void AssertSteamReady(string part)
    {
        Assert.Equal(Height, GifTestHelper.HeaderHeight(part));
        using var frames = GifTestHelper.LoadSteamPart(part); // checks the 0x21 trailer
        Assert.Equal(new[] { 7, 13, 20 }, frames.Select(f => (int)f.AnimationDelay));
        Assert.Equal(150u, frames[0].Width);
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 5000, false)] // the parts are below the size threshold
    [InlineData(false, 0, false)]
    public void Gifsicle_RunsOnlyWhenEnabledAndAboveTheThreshold(bool enabled, int thresholdKB, bool reduced)
    {
        using var dir = new TempDir();
        Split(CreateNoise(dir), form =>
        {
            form.chkGifsicle.Checked = enabled;
            form.numUpDownGifsicleMinKB.Value = thresholdKB;
            form.numUpDownPaletteSicle.Value = 32;
        });

        foreach (string part in Parts(dir))
        {
            AssertSteamReady(part);
            if (reduced) Assert.InRange(ColorCount(part), 2, 32);
            else Assert.InRange(ColorCount(part), 33, 256);
        }
    }

    [Fact]
    public void AutoFit_ShrinksEveryPartBelowTheTarget()
    {
        using var dir = new TempDir();
        string input = CreateNoise(dir);
        Split(input, _ => { });
        Assert.All(Parts(dir), p => Assert.True(new FileInfo(p).Length > 24 * 1024, "the target must require shrinking"));

        Split(input, form =>
        {
            form.chkAutoFitSplit.Checked = true;
            form.numUpDownTargetKB.Minimum = 1;
            form.numUpDownTargetKB.Value = 24;
        });

        foreach (string part in Parts(dir))
        {
            Assert.InRange(new FileInfo(part).Length, 1, 24 * 1024);
            AssertSteamReady(part);
        }
    }

    [Fact]
    public void AutoFit_NamesThePartsThatStayTooLarge()
    {
        using var dir = new TempDir();
        string input = CreateNoise(dir);
        UiTestHost.Run(async ui =>
        {
            ui.Form.chkAutoFitSplit.Checked = true;
            ui.Form.numUpDownTargetKB.Minimum = 1;
            ui.Form.numUpDownTargetKB.Value = 1;
            await GifProcessor.StartProcessing(ui.Form, input);
            var message = Assert.Single(ui.Messages);
            Assert.Equal(MessageBoxIcon.Warning, message.Icon);
            Assert.All(Parts(dir), p => Assert.Contains(Path.GetFileName(p), message.Text));
        });
        Assert.All(Parts(dir), AssertSteamReady);
    }

    [Fact]
    public void AutoFitBatch_FitsSteamPartsAndCopiesSmallFiles()
    {
        using var dir = new TempDir();
        string input = CreateNoise(dir);
        Split(input, _ => { });
        string big = Parts(dir)[0];
        string small = GifTestHelper.CreateColorGif(dir.File("small.gif"), 10, 10, (MagickColors.Red, 10));
        byte[] bigBefore = File.ReadAllBytes(big);

        UiTestHost.Run(async ui =>
        {
            ui.Form.numUpDownTargetKB.Minimum = 1;
            ui.Form.numUpDownTargetKB.Value = 24;
            await GifProcessor.AutoFitGifsToSize(ui.Form, new[] { big, small });
            Assert.Equal(MessageBoxIcon.Information, Assert.Single(ui.Messages).Icon);
        });

        string fitted = dir.File("in_Part1_fit.gif");
        Assert.InRange(new FileInfo(fitted).Length, 1, 24 * 1024);
        AssertSteamReady(fitted);
        Assert.Equal(bigBefore, File.ReadAllBytes(big));
        Assert.Equal(File.ReadAllBytes(small), File.ReadAllBytes(dir.File("small_fit.gif")));
    }

    [Theory]
    [InlineData(765)]
    [InlineData(1532)]
    public void UnsupportedWidth_IsRefused(int width)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), width, 10, (MagickColors.Red, 10));
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.StartProcessing(ui.Form, input);
            var message = Assert.Single(ui.Messages);
            Assert.Equal(MessageBoxIcon.Error, message.Icon);
            Assert.Contains(width.ToString(), message.Text);
            Assert.True(ui.Form.Enabled);
        });
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void ModifyGifFile_ChangesOnlyTheHeightAndTheLastByte()
    {
        using var dir = new TempDir();
        string path = dir.File("a.gif");
        File.WriteAllBytes(path, new byte[] { (byte)'G', (byte)'I', (byte)'F', 4, 5, 6, 7, 8, 9, 10, 11, 0x3B });
        GifProcessor.ModifyGifFile(path, 0x1234);
        Assert.Equal(new byte[] { (byte)'G', (byte)'I', (byte)'F', 4, 5, 6, 7, 8, 0x34, 0x12, 11, 0x21 }, File.ReadAllBytes(path));
    }

    [Fact]
    public void ModifyGifFile_RefusesAFileWithoutAHeader()
    {
        using var dir = new TempDir();
        string path = dir.File("a.gif");
        byte[] tooShort = { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        File.WriteAllBytes(path, tooShort);
        Assert.Throws<InvalidOperationException>(() => GifProcessor.ModifyGifFile(path, 50));
        Assert.Equal(tooShort, File.ReadAllBytes(path));
    }
}

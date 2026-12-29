using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Grid mosaic, resize to 766, tail bytes, and the standalone gifsicle / auto-fit flows.</summary>
public class CoreEngineTests
{
    [Fact]
    public void GridMosaic_Transparent_PunchesHolesInOpaqueGif()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 766, 20, (MagickColors.Red, 7), (MagickColors.Blue, 13));
        string output = dir.File("out.gif");
        var grid = new GridMosaicSettings { ColumnsPerSlot = 2, Rows = 1, LineWidth = 4, Style = GridLineStyle.Transparent };

        UiTestHost.Run(ui => GifProcessor.ApplyGridMosaic(ui.Form, input, output, grid));

        using var result = GifTestHelper.Load(output);
        Assert.Equal(new[] { 7, 13 }, result.Select(f => (int)f.AnimationDelay));
        foreach (var (start, end) in GifProcessor.GetCropRanges(766))
        {
            Assert.Equal(0, GifTestHelper.PixelAt(result[0], (start + end) / 2, 10).A);
            Assert.Equal(0, GifTestHelper.PixelAt(result[1], (start + end) / 2, 10).A);
            GifTestHelper.AssertColor((255, 0, 0), result[0], start + 10, 10);
            GifTestHelper.AssertColor((0, 0, 255), result[1], start + 10, 10);
        }
    }

    [Fact]
    public void ApplyGridLayer_Transparent_PunchesHolesInFrameWithoutAlphaChannel()
    {
        var grid = new GridMosaicSettings { ColumnsPerSlot = 2, Rows = 1, LineWidth = 2, Style = GridLineStyle.Transparent };
        using var layer = GridMosaicRenderer.BuildGridLayer(20, 10, 10, grid);
        using var frame = new MagickImage(MagickColors.Red, 40, 10);
        frame.Alpha(AlphaAction.Off);

        GridMosaicRenderer.ApplyGridLayer(frame, layer, 20, grid.Style);

        Assert.Equal(0, GifTestHelper.PixelAt(frame, 29, 5).A);
        GifTestHelper.AssertColor((255, 0, 0), frame, 9, 5); // the slot to the left is untouched
    }

    [Fact]
    public void ReadGifCanvasSize_ReturnsTheCanvasNotTheFirstFrame()
    {
        using var dir = new TempDir();
        string path = dir.File("in.gif");
        using (var small = new MagickImage(MagickColors.Red, 10, 8))
        {
            small.Page = new MagickGeometry(5, 4, 766, 300);
            small.Write(path);
        }
        Assert.Equal((766u, 300u), GifProcessor.ReadGifCanvasSize(path));
    }

    [Fact]
    public void ResizeGifTo766_AppliesPhotoOrientation()
    {
        using var dir = new TempDir();
        string input = dir.File("photo.jpg");
        using (var photo = new MagickImage(MagickColors.Red, 80, 40) { Orientation = ImageMagick.Orientation.RightTop })
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6); // stored landscape, shown portrait
            photo.SetProfile(exif);
            photo.Write(input);
        }

        GifProcessor.ResizeGifTo766(input, dir.File("out.gif"));

        using var result = new MagickImage(dir.File("out.gif"));
        Assert.Equal((766u, 1532u), (result.Width, result.Height));
    }

    [Fact]
    public void ResizeGifTo766_AcceptsSteamReadyPartWithoutTouchingIt()
    {
        using var dir = new TempDir();
        string input = SteamReady(GifTestHelper.CreateColorGif(dir.File("in.gif"), 20, 10, (MagickColors.Red, 5), (MagickColors.Blue, 9)));
        byte[] before = File.ReadAllBytes(input);

        GifProcessor.ResizeGifTo766(input, dir.File("out.gif"));

        using var result = GifTestHelper.Load(dir.File("out.gif"));
        Assert.Equal(766u, result[0].Width);
        Assert.Equal(new[] { 5, 9 }, result.Select(f => (int)f.AnimationDelay));
        Assert.Equal(before, File.ReadAllBytes(input));
    }

    [Fact]
    public void TailByte_RoundTripChangesOnlyTheLastByte()
    {
        using var dir = new TempDir();
        string path = dir.File("a.gif");
        byte[] standard = { 1, 2, 0x3B, 3, 0x3B };
        byte[] steam = { 1, 2, 0x3B, 3, 0x21 };
        File.WriteAllBytes(path, standard);

        Assert.False(GifProcessor.RestoreGifTailByte(path));
        Assert.True(GifProcessor.ProcessTailByte(path));
        Assert.Equal(steam, File.ReadAllBytes(path));
        Assert.False(GifProcessor.ProcessTailByte(path));
        Assert.True(GifProcessor.RestoreGifTailByte(path));
        Assert.Equal(standard, File.ReadAllBytes(path));

        File.WriteAllBytes(path, Array.Empty<byte>());
        Assert.False(GifProcessor.ProcessTailByte(path));
    }

    [Fact]
    public void WriteTailByte_CountsSkippedFilesInTheProgress()
    {
        using var dir = new TempDir();
        string[] files = Enumerable.Range(0, 4)
            .Select(i => GifTestHelper.CreateColorGif(dir.File($"{i}.gif"), 4, 4, (MagickColors.Red, 10))).ToArray();
        SteamReady(files[0]);
        SteamReady(files[1]);

        UiTestHost.Run(ui =>
        {
            var statuses = new List<string>();
            ui.Form.lblStatus.TextChanged += (_, _) => statuses.Add(ui.Form.lblStatus.Text);
            GifProcessor.WriteTailByteForMultipleGifs(ui.Form, files);
            for (int i = 0; i < files.Length; i++) Assert.Contains($" {i + 1}/4", statuses[i]);
            Assert.Equal(string.Format(Properties.Resources.Message_ProcessedFiles, 2, 4), Assert.Single(ui.Messages).Text);
            return Task.CompletedTask;
        });
        Assert.All(files, f => Assert.Equal(0x21, File.ReadAllBytes(f)[^1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OptimizeSingleGif_KeepsTheTailByte(bool steam)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 20, 10, (MagickColors.Red, 5), (MagickColors.Blue, 9));
        if (steam) SteamReady(input);

        UiTestHost.Run(async ui =>
        {
            await GifProcessor.OptimizeSingleGif(ui.Form, input);
            ui.AssertNoErrors();
        });

        Assert.Equal(steam ? 0x21 : 0x3B, File.ReadAllBytes(dir.File("in_gifsicle.gif"))[^1]);
    }

    [Fact]
    public async Task AutoFit_KeepsTheOriginalWhenItCannotShrink_AndReportsBadFilesWithoutStopping()
    {
        using var dir = new TempDir();
        string bad = dir.File("bad.gif");
        File.WriteAllText(bad, "not a gif at all");
        // Black/white noise that gifsicle has already packed: neither colours nor lossy can shrink it further.
        string packed = NoiseGif(dir.File("packed.gif"), 200, 200, new byte[] { 0, 255 });
        File.WriteAllBytes(packed, await GifsicleWrapper.OptimizeGifInMemory(File.ReadAllBytes(packed),
            new GifsicleWrapper.GifsicleOptions { OptimizeLevel = 3, Colors = 64, Lossy = 200 }));
        SteamReady(packed);
        string shrinkable = SteamReady(NoiseGif(dir.File("grey.gif"), 100, 100, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray()));

        UiTestHost.Run(async ui =>
        {
            ui.Form.numUpDownTargetKB.Minimum = 1;
            ui.Form.numUpDownTargetKB.Value = 1; // keeps the images small
            ui.Form.numUpDownFitAttempts.Value = 2;
            await GifProcessor.AutoFitGifsToSize(ui.Form, new[] { bad, packed, shrinkable });

            var message = Assert.Single(ui.Messages);
            Assert.Equal(MessageBoxIcon.Warning, message.Icon);
            foreach (string name in new[] { "bad.gif: ", "packed.gif: ", "grey.gif: " }) Assert.Contains(name, message.Text);
            Assert.True(ui.Form.Enabled);
        });

        Assert.False(File.Exists(dir.File("bad_fit.gif")));
        Assert.Equal(File.ReadAllBytes(packed), File.ReadAllBytes(dir.File("packed_fit.gif")));
        byte[] fitted = File.ReadAllBytes(dir.File("grey_fit.gif"));
        Assert.True(fitted.Length < new FileInfo(shrinkable).Length);
        Assert.Equal(0x21, fitted[^1]);
    }

    [Fact]
    public void Resources_ContainNoEscapedNewlines()
    {
        foreach (string culture in new[] { "", "zh-TW", "ja" })
        {
            ResourceSet set = Properties.Resources.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(culture), true, false)!;
            foreach (System.Collections.DictionaryEntry entry in set)
            {
                Assert.False(entry.Value is string s && s.Contains("\\n"), $"{culture}: {entry.Key}");
            }
        }
    }

    [Fact]
    public void Theming_LeavesTheEditBoxInsideUpDownControlsBorderless()
    {
        UiTestHost.Run(ui =>
        {
            using var number = new NumericUpDown();
            var editor = number.Controls.OfType<TextBox>().Single();
            var before = editor.BorderStyle;
            foreach (bool dark in new[] { true, false })
            {
                WindowsThemeManager.ApplyThemeToControl(number, dark);
                Assert.Equal(before, editor.BorderStyle);
                Assert.Equal(number.BackColor, editor.BackColor);
            }
            return Task.CompletedTask;
        });
    }

    private static string SteamReady(string path)
    {
        Assert.True(GifProcessor.ProcessTailByte(path));
        return path;
    }

    // Incompressible noise drawn from the given grey levels.
    private static string NoiseGif(string path, int width, int height, byte[] levels)
    {
        var random = new Random(1);
        var pixels = new byte[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = levels[random.Next(levels.Length)];
        using var image = new MagickImage(pixels, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, "I"));
        image.Write(path, MagickFormat.Gif);
        return path;
    }
}

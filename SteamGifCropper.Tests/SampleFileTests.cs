using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>
/// The compose operations on real encoder output (partial frames, local palettes) from TestData, cut to a
/// few frames.
/// </summary>
public class SampleFileTests
{
    private const string Small = "small.gif";             // 400 x 200
    private const string Wide = "wide.gif";               // 1920 x 1080
    private const string Square = "test1_400x400_10s.gif";
    private const string Tall = "test2_100x250_15s.gif";

    // Keeps the frames exactly as the encoder stored them.
    private static string Cut(TempDir dir, string sample, int frames)
    {
        using var clip = new MagickImageCollection(Path.Combine(AppContext.BaseDirectory, "TestData", sample),
            new MagickReadSettings { FrameIndex = 0, FrameCount = (uint)frames });
        Assert.Equal(frames, clip.Count);
        string path = dir.File(sample);
        clip.Write(path);
        return path;
    }

    private static MagickImageCollection Run(string output, Func<GifToolMainForm, Task> operation)
    {
        UiTestHost.Run(async ui =>
        {
            await operation(ui.Form);
            ui.AssertNoErrors();
        });
        return GifTestHelper.Load(output);
    }

    // Mean absolute channel difference (0-255) between `expected` and the same-sized area of `actual` at (x, y).
    private static double Difference(IMagickImage<byte> expected, IMagickImage<byte> actual, int x = 0, int y = 0)
    {
        using var area = actual.CloneArea(x, y, expected.Width, expected.Height);
        using var expectedPixels = expected.GetPixels();
        using var actualPixels = area.GetPixels();
        byte[] e = expectedPixels.ToByteArray(PixelMapping.RGB)!, a = actualPixels.ToByteArray(PixelMapping.RGB)!;
        Assert.Equal(e.Length, a.Length);
        return e.Zip(a, (p, q) => Math.Abs(p - q)).Average();
    }

    private static void AssertSame(IMagickImage<byte> expected, IMagickImage<byte> actual, int x = 0, int y = 0) =>
        Assert.InRange(Difference(expected, actual, x, y), 0, 1);

    [Fact]
    public void ResizeThenSplit_KeepsEveryFrameOfEveryPart()
    {
        using var dir = new TempDir();
        string input = Cut(dir, Small, 5), resized = dir.File("resized.gif");
        using var whole = Run(resized, async form =>
        {
            await Task.Run(() => GifProcessor.ResizeGifTo766(input, resized, form));
            await GifProcessor.StartProcessing(form, resized);
        });
        Assert.Equal((766u, 383u, 5), (whole[0].Width, whole[0].Height, whole.Count));

        int[] starts = { 0, 154, 308, 462, 616 };
        for (int i = 0; i < 5; i++)
        {
            using var part = GifTestHelper.LoadSteamPart(dir.File($"resized_Part{i + 1}.gif"));
            part.Coalesce();
            Assert.Equal(5, part.Count);
            for (int f = 0; f < 5; f++)
            {
                using var expected = whole[f].CloneArea(starts[i], 0, 150, 383);
                AssertSame(expected, part[f]);
            }
        }
    }

    [Fact]
    public void Merge_ShowsBothSources()
    {
        using var dir = new TempDir();
        string tall = Cut(dir, Tall, 4), small = Cut(dir, Small, 4), output = dir.File("out.gif");
        using var result = Run(output, form => GifProcessor.MergeMultipleGifs(new() { tall, small }, output, form));
        using var left = GifTestHelper.Load(tall);
        using var right = GifTestHelper.Load(small);

        Assert.Equal((500u, 250u), (result[0].Width, result[0].Height));
        AssertSame(left[0], result[0]);
        AssertSame(right[0], result[0], x: 100);
        Assert.Equal(0, GifTestHelper.PixelAt(result[0], 300, 225).A); // below the shorter source
    }

    [Fact]
    public void Concatenate_PlaysOneAfterTheOther()
    {
        using var dir = new TempDir();
        string first = Cut(dir, Square, 4), second = Cut(dir, Tall, 6), output = dir.File("out.gif");
        using var result = Run(output, form => GifProcessor.ConcatenateGifs(form,
            new GifConcatenationSettings { GifFilePaths = { first, second }, OutputFilePath = output, UnifyDimensions = false }));
        using var a = GifTestHelper.Load(first);
        using var b = GifTestHelper.Load(second);

        Assert.Equal((400u, 400u), (result[0].Width, result[0].Height));
        Assert.Equal(GifTestHelper.DurationSeconds(a) + GifTestHelper.DurationSeconds(b), GifTestHelper.DurationSeconds(result), 1);
        AssertSame(a[0], result[0]);
        AssertSame(b[^1], result[^1], x: 150, y: 75); // centred
    }

    [Fact]
    public void Overlay_CoversOnlyItsOwnArea()
    {
        using var dir = new TempDir();
        string wide = Cut(dir, Wide, 2), small = Cut(dir, Small, 2), output = dir.File("out.gif");
        using var result = Run(output, form => GifProcessor.RunOverlay(form, wide, small, output, (baseGif, overlay, frames) =>
            GifProcessor.ProcessStaticOverlay(form, baseGif, overlay, frames, 100, 50, resampleBase: false)));
        using var back = GifTestHelper.Load(wide);
        using var front = GifTestHelper.Load(small);

        Assert.Equal(2, result.Count);
        AssertSame(front[0], result[0], x: 100, y: 50);
        using var below = back[1].CloneArea(0, 250, 1920, 830);
        AssertSame(below, result[1], y: 250);
    }

    [Fact]
    public void Reverse_StartsOnTheLastPicture()
    {
        using var dir = new TempDir();
        string input = Cut(dir, Small, 5), output = dir.File("out.gif");
        using var result = Run(output, form => GifProcessor.ReverseGif(form, input, output));
        using var source = GifTestHelper.Load(input);
        AssertSame(source[^1], result[0]);
        AssertSame(source[0], result[^1]);
    }
}

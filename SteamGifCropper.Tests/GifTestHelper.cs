using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>A temp directory that disappears with the test.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("sgc_").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
}

/// <summary>
/// Lowers ImageMagick's memory limit so that the app's large-memory warning appears from 512 MB (its
/// lowest threshold) on every machine.
/// </summary>
internal sealed class MemoryLimit : IDisposable
{
    private readonly ulong _original = ResourceLimits.Memory;
    public MemoryLimit() => ResourceLimits.Memory = 512UL * 1024 * 1024;
    public void Dispose() => ResourceLimits.Memory = _original;
}

internal static class GifTestHelper
{
    public static string CreateGradientGif(string directory, int width, int height, int frames, string startColor, string endColor)
    {
        string path = Path.Combine(directory, Guid.NewGuid().ToString() + ".gif");
        using var collection = new MagickImageCollection();
        for (int i = 0; i < frames; i++)
        {
            var settings = new MagickReadSettings { Width = (uint)width, Height = (uint)height };
            var image = new MagickImage($"gradient:{startColor}-{endColor}", settings);
            image.AnimationDelay = 10;
            image.AnimationTicksPerSecond = 100;
            collection.Add(image);
        }
        collection.Write(path);
        return path;
    }

    /// <summary>
    /// One flat-colour frame per entry (all different, so nothing is merged away on write), with a
    /// small marker square whose position also varies by frame.
    /// </summary>
    public static string CreateColorGif(string path, int width, int height, params (MagickColor Color, int Delay)[] frames)
    {
        using var collection = new MagickImageCollection();
        foreach (var (color, delay) in frames)
        {
            collection.Add(new MagickImage(color, (uint)width, (uint)height)
            {
                AnimationDelay = (uint)delay,
                AnimationTicksPerSecond = 100,
            });
        }
        collection.Write(path);
        return path;
    }

    /// <summary>`count` frames going from dark to bright in one hue, `delay` centiseconds each.</summary>
    public static (MagickColor, int)[] Ramp(int count, int delay, bool red = true) =>
        Enumerable.Range(0, count)
            .Select(i => (byte)(40 + i * 200 / Math.Max(1, count - 1)))
            .Select(v => (red ? new MagickColor(v, 0, 0) : new MagickColor(0, 0, v), delay))
            .ToArray();

    public static MagickImageCollection Load(string path)
    {
        var collection = new MagickImageCollection(path);
        collection.Coalesce();
        return collection;
    }

    public static double DurationSeconds(IEnumerable<IMagickImage<byte>> frames) =>
        frames.Sum(f => (double)f.AnimationDelay / f.AnimationTicksPerSecond);

    public static (int R, int G, int B, int A) PixelAt(IMagickImage<byte> image, int x, int y)
    {
        using var pixels = image.GetPixels();
        var c = pixels.GetPixel(x, y).ToColor()!;
        return (c.R, c.G, c.B, c.A);
    }

    public static void AssertColor((int R, int G, int B) expected, IMagickImage<byte> image, int x, int y, int tolerance = 12)
    {
        var p = PixelAt(image, x, y);
        Assert.True(p.A == 255
                && Math.Abs(p.R - expected.R) <= tolerance
                && Math.Abs(p.G - expected.G) <= tolerance
                && Math.Abs(p.B - expected.B) <= tolerance,
            $"pixel ({x},{y}) is {p}, expected {expected}");
    }

    /// <summary>
    /// Steam parts carry a 0x21 trailer and a header height smaller than the frames. This returns a copy
    /// with a standard trailer so ImageMagick can decode it; the original is left alone.
    /// </summary>
    public static MagickImageCollection LoadSteamPart(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        Assert.Equal(0x21, data[^1]);
        data[^1] = 0x3B;
        return new MagickImageCollection(data);
    }

    public static int HeaderHeight(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return data[8] | (data[9] << 8);
    }
}

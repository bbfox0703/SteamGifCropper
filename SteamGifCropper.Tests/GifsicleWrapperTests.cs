using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SteamGifCropper.Tests;

public class GifsicleWrapperTests
{
    public static IEnumerable<object[]> DitherData => new[]
    {
        new object[] { 1, "--dither=ro64" },
        new object[] { 2, "--dither=o8" },
        new object[] { 3, "-f" }
    };

    [Theory]
    [MemberData(nameof(DitherData))]
    public async Task OptimizeGif_BuildsExpectedArguments(int dither, string expectedFlag)
    {
        string input = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".gif");
        string output = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".gif");
        File.WriteAllBytes(input, Array.Empty<byte>());

        var originalRunner = GifsicleWrapper.ProcessRunner;
        ProcessStartInfo? captured = null;
        try
        {
            GifsicleWrapper.ProcessRunner = psi =>
            {
                captured = psi;
                return Task.FromResult((ExitCode: 0, Output: "", Error: ""));
            };

            var options = new GifsicleWrapper.GifsicleOptions
            {
                OptimizeLevel = 3,
                Colors = 128,
                Lossy = 80,
                Dither = dither
            };

            await GifsicleWrapper.OptimizeGif(input, output, options);

            Assert.NotNull(captured);
            string args = captured!.Arguments;
            Assert.Contains("--optimize=3", args);
            Assert.Contains("--colors=128", args);
            Assert.Contains("--lossy=80", args);
            Assert.Contains(expectedFlag, args);
        }
        finally
        {
            GifsicleWrapper.ProcessRunner = originalRunner;
            if (File.Exists(input)) File.Delete(input);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    [Fact]
    public async Task OptimizeGifInMemory_GifWithoutPictures_Throws()
    {
        // A header and nothing else. Zero bytes of output would pass for a perfectly small file in auto-fit.
        byte[] input = { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 10, 0, 10, 0, 0, 0, 0 };
        await Assert.ThrowsAsync<InvalidDataException>(() => GifsicleWrapper.OptimizeGifInMemory(input));
    }

    [Fact]
    public async Task OptimizeGif_NonexistentInput_Throws()
    {
        string input = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "missing.gif");
        await Assert.ThrowsAsync<FileNotFoundException>(() => GifsicleWrapper.OptimizeGif(input, "out.gif"));
    }

    [Fact]
    public async Task OptimizeGifInMemory_PipesValidSmallerGif()
    {
        // Exercises the binary stdin/stdout pipe against the bundled gifsicle (copied to the test
        // output dir). Aggressive colors/lossy on a 1920x1080 sample must yield a valid, smaller GIF.
        byte[] input = await File.ReadAllBytesAsync(Path.Combine("TestData", "test4_1920x1080_10s.gif"));
        var options = new GifsicleWrapper.GifsicleOptions
        {
            OptimizeLevel = 3,
            Colors = 32,
            Lossy = 120,
            Dither = 0
        };

        byte[] output = await GifsicleWrapper.OptimizeGifInMemory(input, options);

        Assert.NotNull(output);
        Assert.True(output.Length > 6, "output should be a non-trivial GIF");
        // GIF signature "GIF8"
        Assert.Equal((byte)'G', output[0]);
        Assert.Equal((byte)'I', output[1]);
        Assert.Equal((byte)'F', output[2]);
        Assert.Equal((byte)'8', output[3]);
        Assert.True(output.Length < input.Length, "aggressive settings should shrink the GIF");
    }

    [Theory]
    [InlineData("\u6E2C\u8A66.gif", "out.gif")]
    [InlineData("in.gif", "\uD55C\uAE00.gif")]
    public async Task OptimizeGif_NonAsciiPath_Works(string inputName, string outputName)
    {
        string dir = Directory.CreateTempSubdirectory("sgc_").FullName;
        try
        {
            string input = Path.Combine(dir, inputName), output = Path.Combine(dir, outputName);
            try
            {
                File.WriteAllBytes(output, Array.Empty<byte>());
                File.Copy(Path.Combine("TestData", "small.gif"), input);
            }
            catch (FileNotFoundException)
            {
                Assert.Skip("Wine in a non-UTF-8 locale cannot store non-ASCII file names");
            }

            await GifsicleWrapper.OptimizeGif(input, output);
            Assert.Equal("GIF8", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(output), 0, 4));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task OptimizeGifInMemory_DataAfterTheTrailer_IsIgnored()
    {
        byte[] input = File.ReadAllBytes(Path.Combine("TestData", "small.gif"));
        Array.Resize(ref input, input.Length + 2_000_000);
        byte[] output = await GifsicleWrapper.OptimizeGifInMemory(input);
        Assert.Equal(0x3B, output[^1]);
    }

    [Fact]
    public async Task OptimizeGifInMemory_InvalidData_ReportsGifsiclesMessage()
    {
        var ex = await Assert.ThrowsAsync<Exception>(() => GifsicleWrapper.OptimizeGifInMemory(new byte[2_000_000]));
        Assert.Contains("Gifsicle failed", ex.Message);
    }

    [Fact]
    public async Task PipeThroughProcess_ChildThatNeverReadsItsInput_TimesOut()
    {
        var originalTimeout = GifsicleWrapper.ProcessTimeout;
        GifsicleWrapper.ProcessTimeout = TimeSpan.FromSeconds(1);
        try
        {
            var startInfo = new ProcessStartInfo("ping", "-n 20 127.0.0.1")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            var watch = Stopwatch.StartNew();
            await Assert.ThrowsAsync<TimeoutException>(() => GifsicleWrapper.PipeThroughProcess(startInfo, new byte[5_000_000]));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed}");
        }
        finally
        {
            GifsicleWrapper.ProcessTimeout = originalTimeout;
        }
    }

    [Fact]
    public async Task OptimizeGifInMemory_EmptyInput_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => GifsicleWrapper.OptimizeGifInMemory(Array.Empty<byte>()));
    }
}

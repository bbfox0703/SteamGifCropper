using System.Globalization;
using System.Threading;
using GifProcessorApp;
using ImageMagick;
using AppResources = SteamGifCropper.Properties.Resources;

namespace SteamGifCropper.Tests;

public class ProgramTests
{
    // The tests have no App.config, so what is not on the command line falls back to 4096 / 8192 MB.
    [Theory]
    [InlineData("", 4096, 8192)]
    [InlineData("--memory-limit=512 --disk-limit=1024", 512, 1024)]
    [InlineData("--DISK-LIMIT=1024", 4096, 1024)]
    [InlineData("--memory-limit=lots --disk-limit=-5 --other=7", 4096, 8192)]
    [InlineData("--memory-limit=512 --memory-limit=", 512, 8192)]
    public void ResourceLimits_ComeFromTheCommandLineOrTheDefaults(string commandLine, int memoryMb, int diskMb)
    {
        var (memory, disk) = (ResourceLimits.Memory, ResourceLimits.Disk);
        try
        {
            Program.ConfigureResourceLimits(commandLine.Split(' '));
            Assert.Equal(((ulong)memoryMb << 20, (ulong)diskMb << 20), (ResourceLimits.Memory, ResourceLimits.Disk));
        }
        finally
        {
            ResourceLimits.Memory = memory;
            ResourceLimits.Disk = disk;
        }
    }

    [Theory]
    [InlineData("zh-HK", "就緒")]
    [InlineData("ja-JP", "準備完了")]
    [InlineData("fr-FR", "Ready")]
    public void Startup_UsesTheDisplayLanguage(string display, string ready)
    {
        var ui = new Thread(() =>
        {
            Thread.CurrentThread.CurrentUICulture = new CultureInfo(display);
            Program.InitializeLocalization(null);
        });
        try
        {
            ui.Start();
            ui.Join();
            Assert.Equal(ready, AppResources.Status_Ready);
        }
        finally
        {
            Program.InitializeLocalization("en");
        }
    }
}

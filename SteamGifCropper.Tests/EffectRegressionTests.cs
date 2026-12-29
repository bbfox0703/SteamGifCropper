using System;
using System.Linq;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>Unusual inputs and settings through the real engine.</summary>
public class EffectRegressionTests
{
    private static void Run(Func<UiTestHost.Session, System.Threading.Tasks.Task> body) =>
        UiTestHost.Run(async ui =>
        {
            await body(ui);
            ui.AssertNoErrors();
        });

    private static string CreateGradient(string path, uint width, uint height)
    {
        using var image = new MagickImage("gradient:red-blue", new MagickReadSettings { Width = width, Height = height });
        image.Write(path);
        return path;
    }

    [Fact]
    public void PlayOnceGif_BecomesALoopingEffect()
    {
        using var dir = new TempDir();
        string input = dir.File("in.gif"), output = dir.File("out.gif");
        using (var frames = new MagickImageCollection())
        {
            foreach (var (color, delay) in GifTestHelper.Ramp(4, 10))
            {
                frames.Add(new MagickImage(color, 24, 20) { AnimationDelay = (uint)delay, AnimationTicksPerSecond = 100, AnimationIterations = 1 });
            }
            frames.Write(input);
        }
        Run(ui => GifProcessor.RunQuicksand(ui.Form, new QuicksandSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = true, PlayGifDuringFlow = true,
            KeepOriginalSize = true, DurationSeconds = 0.2, Layers = 2,
        }));
        using var result = GifTestHelper.Load(output);
        Assert.Equal(0u, result[0].AnimationIterations);
    }

    [Fact]
    public void Morph_LetterboxedB_ShowsNoLeftoverOfAWhenReloaded()
    {
        using var dir = new TempDir();
        string a = CreateGradient(dir.File("a.png"), 80, 60), output = dir.File("out.gif");
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 40, 60, GifTestHelper.Ramp(5, 10, red: false));
        Run(ui => GifProcessor.RunMorph(ui.Form, new MorphSettings
        {
            InputAPath = a, InputBPath = b, OutputPath = output, Style = MorphStyle.Spotlight, KeepOriginalSize = true,
            PreRollSeconds = 0.1, MorphSeconds = 0.3, Fps = 10, SpotlightRadius = 15, SpotlightExpandSeconds = 0.1,
        }));
        using var result = GifProcessor.LoadCoalesced(output);
        Assert.Equal(0, GifTestHelper.PixelAt(result[^1], 5, 30).A);
        GifTestHelper.AssertColor((0, 0, 240), result[^1], 40, 30);
    }

    [Fact]
    public void CmykPhoto_KeepsItsColours_InEngineAndPreview()
    {
        using var dir = new TempDir();
        string path = dir.File("in.jpg");
        using (var photo = new MagickImage(new MagickColor(200, 30, 30), 32, 32) { ColorSpace = ColorSpace.CMYK })
        {
            photo.Write(path);
        }
        using var loaded = GifProcessor.LoadCoalesced(path);
        GifTestHelper.AssertColor((200, 30, 30), loaded[0], 16, 16);
        using var preview = DialogHelpers.LoadFirstFrame(path);
        GifTestHelper.AssertColor((200, 30, 30), preview, 16, 16);
    }

    [Fact]
    public void ZeroDelayGif_StillGetsTheEffect_AtBrowserSpeed()
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 60, 40, GifTestHelper.Ramp(10, 0));
        string output = dir.File("out.gif");
        Run(ui => GifProcessor.RunRain(ui.Form, new RainSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = true, PlayGifDuringRain = true,
            KeepOriginalSize = true, DurationSeconds = 5, RainAmount = 100, FadeOut = false,
        }));

        using var result = GifTestHelper.Load(output);
        Assert.Equal(1.0, GifTestHelper.DurationSeconds(result), 2);
        using var stats = (MagickImage)result[5].Clone();
        Assert.True(stats.Histogram().Count > 1, "no rain was drawn");
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    public void StaticEffect_LastsTheRequestedTime_AtAnyFps(int fps)
    {
        using var dir = new TempDir();
        string input = CreateGradient(dir.File("in.png"), 16, 12), output = dir.File("out.gif");
        Run(ui => GifProcessor.RunQuicksand(ui.Form, new QuicksandSettings
        {
            InputFilePath = input, OutputFilePath = output, KeepOriginalSize = true,
            DurationSeconds = 1, Fps = fps, Layers = 3,
        }));
        using var result = GifTestHelper.Load(output);
        Assert.Equal(1.0, GifTestHelper.DurationSeconds(result), 2);
    }

    [Theory]
    [InlineData(QuicksandFlowAxis.Horizontal)]
    [InlineData(QuicksandFlowAxis.Vertical)]
    public void Quicksand_MoreLayersThanPixels_Works(QuicksandFlowAxis axis)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 24, 20, GifTestHelper.Ramp(4, 10));
        string output = dir.File("out.gif");
        Run(ui => GifProcessor.RunQuicksand(ui.Form, new QuicksandSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = true, PlayGifDuringFlow = true,
            KeepOriginalSize = true, DurationSeconds = 0.4, Layers = 64, Axis = axis,
        }));
        using var result = GifTestHelper.Load(output);
        GifTestHelper.AssertColor((240, 0, 0), result[^1], 12, 19);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SlotMachine_NeverPunchesHolesBetweenTheReels(bool playAlong)
    {
        using var dir = new TempDir();
        string input = GifTestHelper.CreateColorGif(dir.File("in.gif"), 766, 24, GifTestHelper.Ramp(6, 10));
        string output = dir.File("out.gif");
        Run(ui => GifProcessor.RunSlotMachine(ui.Form, new SlotMachineSettings
        {
            InputFilePath = input, OutputFilePath = output, IsGif = true, PlayGifDuringSpin = playAlong,
            DurationSeconds = 0.3, BounceSeconds = 0.1, Fps = 10, Spins = 1,
        }));
        using var result = GifTestHelper.Load(output);
        Assert.All(result, frame =>
        {
            Assert.Equal(255, GifTestHelper.PixelAt(frame, 151, 12).A); // gap
            Assert.Equal(255, GifTestHelper.PixelAt(frame, 75, 12).A);  // reel
        });
    }

    [Fact]
    public void SlotMachine_AsksBeforeAHugeBuild_AndCancelsQuietly()
    {
        using var dir = new TempDir();
        string input = CreateGradient(dir.File("in.png"), 766, 1500), output = dir.File("out.gif");
        UiTestHost.Run(async ui =>
        {
            ui.Answer = System.Windows.Forms.DialogResult.No;
            await GifProcessor.RunSlotMachine(ui.Form, new SlotMachineSettings
            {
                InputFilePath = input, OutputFilePath = output, DurationSeconds = 10, Fps = 50, BounceSeconds = 3, HoldSeconds = 10,
            });
            var message = Assert.Single(ui.Messages);
            Assert.Equal(System.Windows.Forms.MessageBoxButtons.YesNo, message.Buttons);
        });
        Assert.False(System.IO.File.Exists(output));
    }

    [Fact]
    public void Morph_BetweenStillImages_HasPreRollMorphAndHold()
    {
        using var dir = new TempDir();
        string a = dir.File("a.png"), b = dir.File("b.png"), output = dir.File("out.gif");
        using (var image = new MagickImage(MagickColors.Red, 40, 30)) image.Write(a);
        using (var image = new MagickImage(MagickColors.Blue, 40, 30)) image.Write(b);
        Run(ui => GifProcessor.RunMorph(ui.Form, new MorphSettings
        {
            InputAPath = a, InputBPath = b, OutputPath = output, KeepOriginalSize = true,
            PreRollSeconds = 0.5, MorphSeconds = 0.6, Fps = 10, Style = MorphStyle.WaterFill,
        }));
        using var result = GifTestHelper.Load(output);
        Assert.Equal(0.5 + 0.6 + 1.0, GifTestHelper.DurationSeconds(result), 2);
        GifTestHelper.AssertColor((255, 0, 0), result[0], 20, 15);
        GifTestHelper.AssertColor((0, 0, 255), result[^1], 20, 0);
    }

    [Theory]
    [InlineData(MorphStyle.RaindropReveal)]
    [InlineData(MorphStyle.TileFlip)]
    [InlineData(MorphStyle.Spotlight)]
    [InlineData(MorphStyle.Jigsaw)]
    [InlineData(MorphStyle.Brick)]
    [InlineData(MorphStyle.WaterFill)]
    public void Morph_TinyCanvas_MaximumDivisions_AndLetterboxedB(MorphStyle style)
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), 14, 12, GifTestHelper.Ramp(3, 10));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), 28, 8, GifTestHelper.Ramp(8, 10, red: false));
        string output = dir.File("out.gif");
        Run(ui => GifProcessor.RunMorph(ui.Form, new MorphSettings
        {
            InputAPath = a, InputBPath = b, OutputPath = output, Style = style, KeepOriginalSize = true,
            PreRollSeconds = 0.2, MorphSeconds = 0.4, Fps = 10, Divisions = 40, BrickPieces = 30, SpotlightExpandSeconds = 0.2,
        }));
        using var result = GifTestHelper.Load(output);
        Assert.Equal(0.2 + 0.8, GifTestHelper.DurationSeconds(result), 2);
        Assert.Equal((14u, 12u), (result[0].Width, result[0].Height));
        GifTestHelper.AssertColor((0, 0, 240), result[^1], 7, 6);
        Assert.Equal(0, GifTestHelper.PixelAt(result[^1], 7, 0).A); // B's letterbox bar: A is gone
    }

    [Fact]
    public void BuildFrames_ReleasesFinishedFrames_WhenALaterOneFails()
    {
        IMagickImage<byte>? first = null;
        UiTestHost.Run(ui =>
        {
            Assert.Throws<InvalidOperationException>(() => GifProcessor.BuildFrames(ui.Form, "", 3, i =>
            {
                if (i == 1) throw new InvalidOperationException();
                return (first = new MagickImage(MagickColors.Red, 4, 4), 10);
            }));
            return System.Threading.Tasks.Task.CompletedTask;
        });
        Assert.Throws<ObjectDisposedException>(() => first!.Clone());
    }

    [Fact]
    public void RipplePicker_ShowsSidewaysPhotosUpright_LikeTheEngine()
    {
        using var dir = new TempDir();
        string photo = dir.File("photo.jpg");
        using (var image = new MagickImage(MagickColors.Red, 40, 20))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.SetProfile(exif);
            image.Orientation = ImageMagick.Orientation.RightTop;
            image.Write(photo);
        }
        using var preview = RippleDialog.RenderCanvasFrame0(photo, keepSize: true, out int width, out int height);
        using var loaded = GifProcessor.LoadCoalesced(photo);
        Assert.Equal((20, 40), (width, height));
        Assert.Equal((loaded[0].Width, loaded[0].Height), ((uint)width, (uint)height));
        Assert.True(RippleDialog.TryGetSourceSize(photo, out int headerWidth, out int headerHeight));
        Assert.Equal((width, height), (headerWidth, headerHeight));
    }
}

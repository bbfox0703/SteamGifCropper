using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;
using ImageMagick;

namespace SteamGifCropper.Tests;

/// <summary>
/// What the user sees while an operation runs and when it cannot finish: progress bar, status line, form
/// state, message boxes and leftover files.
/// </summary>
public class OperationFeedbackTests
{
    private delegate Task Operation(GifToolMainForm form, string a, string b, string output);

    private static readonly Dictionary<string, Operation> Operations = new()
    {
        ["split"] = (form, a, _, _) => GifProcessor.StartProcessing(form, a),
        ["merge"] = (form, a, b, output) => GifProcessor.MergeMultipleGifs(new() { a, b }, output, form),
        ["merge five"] = (form, a, b, _) => GifProcessor.MergeAndSplitFiveGifs(form, new() { a, b, a, b, a }),
        ["concatenate"] = (form, a, b, output) => GifProcessor.ConcatenateGifs(form, new GifConcatenationSettings
        {
            GifFilePaths = { a, b }, OutputFilePath = output, Transition = TransitionType.Fade, TransitionDuration = 0.3f,
        }),
        ["overlay"] = (form, a, b, output) => GifProcessor.RunOverlay(form, a, b, output, (baseGif, overlay, result) =>
            GifProcessor.ProcessStaticOverlay(form, baseGif, overlay, result, 5, 0, resampleBase: false)),
        ["reverse"] = (form, a, _, output) => GifProcessor.ReverseGif(form, a, output),
        ["gifsicle"] = (form, a, _, _) => GifProcessor.OptimizeSingleGif(form, a),
        ["quicksand"] = (form, a, _, output) => GifProcessor.RunQuicksand(form, new QuicksandSettings
        {
            InputFilePath = a, OutputFilePath = output, IsGif = true, PlayGifDuringFlow = true, DurationSeconds = 0.4, Layers = 4,
        }),
        ["slot machine"] = (form, a, _, output) => GifProcessor.RunSlotMachine(form, new SlotMachineSettings
        {
            InputFilePath = a, OutputFilePath = output, IsGif = true, PlayGifDuringSpin = true, DurationSeconds = 0.4, BounceSeconds = 0.1, Spins = 1,
        }),
        ["morph"] = (form, a, b, output) => GifProcessor.RunMorph(form, new MorphSettings
        {
            InputAPath = a, InputBPath = b, OutputPath = output, PreRollSeconds = 0.2, MorphSeconds = 0.4, Fps = 10,
        }),
    };

    public static TheoryData<string> All => new(Operations.Keys);
    public static TheoryData<string> WithChosenOutput => new("concatenate", "overlay", "reverse", "quicksand", "slot machine", "morph");

    private static (string A, string B) CreateSources(TempDir dir) =>
        (GifTestHelper.CreateColorGif(dir.File("a.gif"), 766, 12, GifTestHelper.Ramp(12, 10)),
         GifTestHelper.CreateColorGif(dir.File("b.gif"), 766, 12, GifTestHelper.Ramp(12, 10, red: false)));

    private static void AssertReady(GifToolMainForm form)
    {
        Assert.True(form.Enabled, "the form must be usable again");
        Assert.Equal(0, form.pBarTaskStatus.Value);
    }

    [Theory]
    [MemberData(nameof(All))]
    public void ProgressMovesToTheEnd_ThenTheFormIsReadyAgain(string operation)
    {
        using var dir = new TempDir();
        var (a, b) = CreateSources(dir);
        UiTestHost.Run(async ui =>
        {
            var bar = ui.Form.pBarTaskStatus;
            _ = bar.Handle;
            var positions = new List<double>();
            var statuses = new List<string>();
            var enabled = new List<bool>();
            bar.Invalidated += (_, _) => positions.Add((double)bar.Value / bar.Maximum); // repainted on every change
            ui.Form.lblStatus.TextChanged += (_, _) => statuses.Add(ui.Form.lblStatus.Text);
            ui.Form.EnabledChanged += (_, _) => enabled.Add(ui.Form.Enabled);

            await Operations[operation](ui.Form, a, b, dir.File("out.gif"));

            ui.AssertNoErrors();
            Assert.Equal(new[] { false, true }, enabled);
            if (operation != "reverse") // FFmpeg, where installed, finishes this short clip without reporting
            {
                Assert.Contains(positions, p => p > 0 && p < 1);
            }
            Assert.Contains(1.0, positions);
            AssertReady(ui.Form);
            Assert.True(statuses.Count > 2, "the status line must follow the work");
            foreach (string status in statuses)
            {
                foreach (Match m in Regex.Matches(status, @"(\d+)%")) Assert.InRange(int.Parse(m.Groups[1].Value), 0, 100);
                foreach (Match m in Regex.Matches(status, @"(\d+)/(\d+)")) Assert.InRange(int.Parse(m.Groups[1].Value), 1, int.Parse(m.Groups[2].Value));
            }
        });
    }

    [Theory]
    [MemberData(nameof(All))]
    public void CorruptInput_ReportsAnErrorAndTouchesNoFile(string operation)
    {
        using var dir = new TempDir();
        var (a, b) = CreateSources(dir);
        byte[] complete = File.ReadAllBytes(a);
        string output = dir.File("out.gif");
        File.WriteAllText(output, "old result");
        // The download stopped before the first picture was complete, or somewhere in the middle.
        // (FFmpeg, where installed, reverses what it can still read of the latter.)
        foreach (int length in operation == "reverse" ? new[] { 30 } : new[] { 30, complete.Length / 2 })
        {
            File.WriteAllBytes(a, complete[..length]);
            UiTestHost.Run(async ui =>
            {
                await Operations[operation](ui.Form, a, b, output);
                Assert.Equal(MessageBoxIcon.Error, Assert.Single(ui.Messages).Icon);
                AssertReady(ui.Form);
            });
            Assert.Equal("old result", File.ReadAllText(output));
            Assert.Equal(new[] { "a.gif", "b.gif", "out.gif" }, Directory.GetFiles(dir.Path).Select(Path.GetFileName).Order());
        }
    }

    [Theory]
    [MemberData(nameof(WithChosenOutput))]
    public void UnwritableOutput_ReportsAnError(string operation)
    {
        using var dir = new TempDir();
        var (a, b) = CreateSources(dir);
        string locked = dir.File("locked.gif");
        File.WriteAllText(locked, "in use");
        using var viewer = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read);

        foreach (string output in new[] { Path.Combine(dir.Path, "missing", "out.gif"), locked })
        {
            UiTestHost.Run(async ui =>
            {
                await Operations[operation](ui.Form, a, b, output);
                Assert.Equal(MessageBoxIcon.Error, Assert.Single(ui.Messages).Icon);
                AssertReady(ui.Form);
            });
        }
        Assert.Equal("in use".Length, viewer.Length);
    }

    // Details from ImageMagick stay English, but the sentence around them must not.
    [Theory]
    [MemberData(nameof(All))]
    public void MessagesFollowTheLanguage(string operation)
    {
        using var dir = new TempDir();
        var (a, b) = CreateSources(dir);
        UiTestHost.Run(async ui =>
        {
            Program.InitializeLocalization("zh-TW");
            try
            {
                await Operations[operation](ui.Form, a, b, dir.File("out.gif"));
                File.WriteAllBytes(a, File.ReadAllBytes(a)[..20]); // now the same operation fails
                await Operations[operation](ui.Form, a, b, dir.File("out.gif"));
            }
            finally
            {
                Program.InitializeLocalization("en");
            }
            Assert.Equal(new[] { MessageBoxIcon.Information, MessageBoxIcon.Error }, ui.Messages.Select(m => m.Icon));
            Assert.All(ui.Messages, m =>
            {
                Assert.Matches(@"[\u4e00-\u9fff]", m.Caption);
                Assert.Matches(@"^[^:：\n]*[\u4e00-\u9fff]", m.Text);
            });
        });
    }

    [Fact]
    public void Merge_CreatesTheMissingOutputFolder()
    {
        using var dir = new TempDir();
        var (a, b) = CreateSources(dir);
        string output = Path.Combine(dir.Path, "new", "folder", "out.gif");
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.MergeMultipleGifs(new() { a, b }, output, ui.Form);
            ui.AssertNoErrors();
        });
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void Split_WhenAPartIsInUse_ReportsAnError()
    {
        using var dir = new TempDir();
        var (a, _) = CreateSources(dir);
        using var viewer = new FileStream(dir.File("a_Part2.gif"), FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        UiTestHost.Run(async ui =>
        {
            await GifProcessor.StartProcessing(ui.Form, a);
            Assert.Equal(MessageBoxIcon.Error, Assert.Single(ui.Messages).Icon);
            AssertReady(ui.Form);
        });
    }

    // The sources are tiny; the canvas that holds them all, or the long morph, needs more than 512 MB.
    [Theory]
    [InlineData("merge", 6000, 1, 1, 6000, 5)]
    [InlineData("concatenate", 6000, 1, 1, 6000, 5)]
    [InlineData("merge five", 153, 1, 4, 100, 60)] // the narrow clips are scaled to 153 x 3825
    [InlineData("long morph", 100, 100, 100, 100, 1)]
    public void DeclinedMemoryWarning_WritesNothingAndClaimsNoSuccess(string operation, int aw, int ah, int bw, int bh, int frames)
    {
        using var dir = new TempDir();
        string a = GifTestHelper.CreateColorGif(dir.File("a.gif"), aw, ah, GifTestHelper.Ramp(frames, 10));
        string b = GifTestHelper.CreateColorGif(dir.File("b.gif"), bw, bh, GifTestHelper.Ramp(frames, 10, red: false));
        Operation run = operation == "long morph"
            ? (form, _, _, output) => GifProcessor.RunMorph(form, new MorphSettings
            {
                InputAPath = a, InputBPath = b, OutputPath = output, KeepOriginalSize = true, MorphSeconds = 1500, Fps = 10,
            })
            : Operations[operation];

        UiTestHost.Run(async ui =>
        {
            ui.Answer = DialogResult.No;
            using var limit = new MemoryLimit();
            await run(ui.Form, a, b, dir.File("out.gif"));
            Assert.Equal(MessageBoxButtons.YesNo, Assert.Single(ui.Messages).Buttons);
            AssertReady(ui.Form);
        });
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }
}

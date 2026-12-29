using FFMpegCore;
using FFMpegCore.Exceptions;
using FFMpegCore.Pipes;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        public static async Task ConvertMp4ToGif(GifToolMainForm mainForm)
        {
            // Check if FFmpeg is available with detailed diagnostics
            var (isAvailable, ffmpegPath, ffmpegVersion, error) = GetFFmpegDiagnostics();
            
            if (!isAvailable)
            {
                string errorPart = string.IsNullOrEmpty(error) ? string.Empty : string.Format(Resources.Error_Occurred, error) + "\n";
                string diagMessage = string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_FFmpegRequiredMessage,
                                                   ffmpegPath ?? Resources.Mp4ToGif_FFmpegPathNotFound,
                                                   ffmpegVersion ?? "-",
                                                   errorPart);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                diagMessage,
                                SteamGifCropper.Properties.Resources.Title_FFmpegRequired,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                return;
            }

            using (var dialog = new Mp4ToGifDialog())
            {
                if (dialog.ShowDialog() != DialogResult.OK) return;

                await ConvertMp4ToGif(mainForm, dialog.InputFilePath, dialog.OutputFilePath, dialog.StartTime, dialog.Duration);
            }
        }

        internal static async Task ConvertMp4ToGif(GifToolMainForm mainForm, string inputPath, string outputPath,
            TimeSpan startTime, TimeSpan duration)
        {
            int targetFramerate = (int)mainForm.numUpDownFramerate.Value;
            mainForm.Enabled = false;
            // Moved into place at the end, so a failed run neither leaves a partial file nor destroys an existing one.
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath)), $"{Guid.NewGuid():N}.tmp.gif");
            try
            {
                mainForm.pBarTaskStatus.Visible = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_ConvertingVideo);
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);

                TimeSpan clipLength = await ProbeDuration(inputPath);
                if (clipLength > TimeSpan.Zero && startTime >= clipLength)
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                        string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_Error_StartPastEnd, startTime, clipLength),
                        SteamGifCropper.Properties.Resources.Title_Mp4ToGifError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // Drive the bar from FFmpeg's real transcode progress (no more fake delays).
                try
                {
                    await ProcessWithOptimizedCpu(inputPath, temp, startTime, duration, clipLength, targetFramerate,
                        p =>
                        {
                            SetProgressBar(mainForm.pBarTaskStatus, p, 100);
                            SetStatusText(mainForm, $"{SteamGifCropper.Properties.Resources.Status_ConvertingVideo} ({p}%)");
                        });
                }
                catch (FFMpegProcessException ex) when (startTime > TimeSpan.Zero
                    && ex.Result.StandardError.Any(line => line.Contains("nothing was encoded")))
                {
                    // No picture after the start time, although it lies within the clip: the sound lasts longer
                    // than the picture. FFmpeg leaves an empty file, which is reported below.
                }

                var converted = new FileInfo(temp);
                if (!converted.Exists || converted.Length == 0)
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm, Resources.Mp4ToGif_Error_NoPictures,
                        Resources.Title_Mp4ToGifError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                File.Move(temp, outputPath, true);

                SetProgressBar(mainForm.pBarTaskStatus, 100, mainForm.pBarTaskStatus.Maximum);
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Mp4ToGif_Success);
                
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                              string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_SuccessMessage, Path.GetFileName(outputPath)),
                              SteamGifCropper.Properties.Resources.Title_Success, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                string detailedError = ex.ToString();
                string userFriendlyMessage;

                // Capture detailed FFmpeg output if available
                string ffmpegOutput = null;
                string logFilePath = null;
                if (ex is FFMpegProcessException { Result.StandardError.Count: > 0 } ffmpegException)
                {
                    ffmpegOutput = string.Join(Environment.NewLine, ffmpegException.Result.StandardError);
                    try
                    {
                        string logDirectory = Path.GetDirectoryName(outputPath);
                        if (string.IsNullOrEmpty(logDirectory) || !Directory.Exists(logDirectory))
                            logDirectory = Path.GetTempPath();

                        logFilePath = Path.Combine(logDirectory, "ffmpeg_error.log");
                        File.WriteAllText(logFilePath, ffmpegOutput);
                    }
                    catch
                    {
                        // Ignore logging failures
                    }
                }

                if (ex.Message.Contains("Invalid data found") || ex.Message.Contains("moov atom not found"))
                {
                    userFriendlyMessage = SteamGifCropper.Properties.Resources.Mp4ToGif_Error_CorruptedInput;
                }
                else if (ex.Message.Contains("No such file or directory") || ex.Message.Contains("not found"))
                {
                    userFriendlyMessage = SteamGifCropper.Properties.Resources.Mp4ToGif_Error_FFmpegNotFound;
                }
                else if (ex.Message.Contains("Permission denied") || ex.Message.Contains("Access is denied"))
                {
                    userFriendlyMessage = SteamGifCropper.Properties.Resources.Mp4ToGif_Error_PermissionDenied;
                }
                else
                {
                    userFriendlyMessage = SteamGifCropper.Properties.Resources.Mp4ToGif_Error_Unexpected;
                }

                // Append FFmpeg stderr details
                if (!string.IsNullOrEmpty(ffmpegOutput))
                {
                    if (!string.IsNullOrEmpty(logFilePath))
                    {
                        userFriendlyMessage += string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_Error_DetailsSaved, logFilePath);
                    }
                    else
                    {
                        string truncated = ffmpegOutput.Length > 500 ? ffmpegOutput.Substring(0, 500) + "..." : ffmpegOutput;
                        userFriendlyMessage += string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_Error_FFmpegOutputTruncated, truncated);
                    }
                }

                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                              string.Format(SteamGifCropper.Properties.Resources.Mp4ToGif_ErrorMessageDetails,
                                              userFriendlyMessage, inputPath, outputPath, startTime, duration, ex.Message),
                              SteamGifCropper.Properties.Resources.Title_Mp4ToGifError, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Ready);
            }
        }

        private static async Task ProcessWithOptimizedCpu(string inputPath, string outputPath, TimeSpan startTime,
            TimeSpan duration, TimeSpan clipLength, int targetFramerate, Action<int> onProgress)
        {
            // Length the bar maps against: the requested segment, or everything after the start time.
            // Zero (unknown) leaves the bar alone rather than faking progress.
            TimeSpan total = duration > MinSegment ? duration : clipLength - startTime;

            async Task Run(bool seekInput)
            {
                var processor = BuildMp4ToGifArguments(inputPath, outputPath, startTime, duration, targetFramerate, seekInput);
                if (total > TimeSpan.Zero)
                {
                    processor = processor.NotifyOnPercentageProgress(p => onProgress((int)p), total);
                }
                await RunFfmpeg(processor, CreateFfmpegCancellationToken());
            }

            try
            {
                await Run(seekInput: false);
            }
            catch (FFMpegProcessException ex) when (ex.Result.StandardError.Any(line =>
                line.Contains("partial file") || line.Contains("Invalid argument") || line.Contains("Error during demuxing")))
            {
                // Some files only decode reliably when FFmpeg seeks in the input instead of the output.
                await Run(seekInput: true);
            }
        }

        // Shorter requested durations are treated as "no duration": convert to the end of the video.
        private static readonly TimeSpan MinSegment = TimeSpan.FromSeconds(0.1);

        // The requested segment is cut from the decoded output or, with seekInput, while reading the input.
        internal static FFMpegArgumentProcessor BuildMp4ToGifArguments(string inputPath, string outputPath,
            TimeSpan startTime, TimeSpan duration, int targetFramerate, bool seekInput)
        {
            TimeSpan? start = startTime > TimeSpan.Zero ? startTime : null; // null: no argument
            TimeSpan? length = duration > MinSegment ? duration : null;

            return FFMpegArguments
                .FromFileInput(inputPath, true, options =>
                {
                    if (seekInput) options.WithStartTime(start).WithDuration(length);
                })
                .OutputToFile(outputPath, true, options =>
                {
                    options.ForceFormat("gif");
                    if (!seekInput) options.WithStartTime(start).WithDuration(length);
                    options.WithFrameRate(targetFramerate)
                           .WithCustomArgument("-pix_fmt rgb8")
                           .WithCustomArgument("-an");
                    if (seekInput) options.WithCustomArgument("-avoid_negative_ts make_zero"); // Handle timing issues
                    ApplyThreadLimit(options);
                });
        }

        // Clip length from FFProbe, or zero if it cannot be determined.
        private static async Task<TimeSpan> ProbeDuration(string inputPath)
        {
            try { return (await FFProbe.AnalyseAsync(inputPath)).Duration; }
            catch { return TimeSpan.Zero; }
        }

        private static (bool isAvailable, string ffmpegPath, string version, string error) GetFFmpegDiagnostics()
        {
            try
            {
                // First, try to find FFmpeg in PATH
                string ffmpegPath = "ffmpeg"; // Will use PATH lookup

                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = "-version",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    }
                };

                process.Start();
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();

                bool finished = process.WaitForExit(5000); // Wait max 5 seconds

                if (!finished)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception ex)
                    {
                        // Log process kill failure but don't throw
                        System.Diagnostics.Debug.WriteLine($"Failed to kill FFmpeg process: {ex.Message}");
                    }
                    return (false, ffmpegPath, null, string.Format(Resources.Error_ProcessTimeout, "FFmpeg", 5));
                }

                if (process.ExitCode == 0 && (output.Contains("ffmpeg version") || output.Contains("configuration:")))
                {
                    // Extract version from output
                    string version = "Unknown";
                    var lines = output.Split('\n');
                    if (lines.Length > 0 && lines[0].Contains("ffmpeg version"))
                    {
                        version = lines[0].Trim();
                    }

                    return (true, ffmpegPath, version, null);
                }
                else
                {
                    return (false, ffmpegPath, null, $"Exit code: {process.ExitCode}, Output: {output}, Error: {error}");
                }
            }
            catch (Exception ex)
            {
                return (false, null, null, ex.Message);
            }
        }

        // One palette for the whole animation: a palette taken from a single frame would ruin the other scenes.
        // The constant frame rate comes first because `reverse` keeps the timestamps in their original order,
        // which would give every picture the display time of its mirror image.
        internal static string ReverseFilter(int fps) =>
            $"[0:v]fps={fps},reverse,split[s0][s1];[s0]palettegen=stats_mode=full[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3";

        internal static void ReverseWithMagick(GifToolMainForm mainForm, string inputFilePath, string outputFilePath)
        {
            using var collection = LoadCoalesceWithProgress(mainForm, inputFilePath);
            uint iterations = collection[0].AnimationIterations; // the loop count lives on the first frame
            collection.Reverse();
            collection[0].AnimationIterations = iterations;
            OptimizeAndWriteWithProgress(mainForm, collection, outputFilePath);
        }

        public static async Task ReverseGif(GifToolMainForm mainForm)
        {
            using (var openFileDialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.FileDialog_SelectGifToReverse ?? "Select a GIF file to reverse"
            })
            {
                if (openFileDialog.ShowDialog() != DialogResult.OK) return;

                string inputFilePath = openFileDialog.FileName;
                ImageInputValidator.ValidateGif(inputFilePath);
                string inputFileName = Path.GetFileNameWithoutExtension(inputFilePath);
                string inputDirectory = Path.GetDirectoryName(inputFilePath);
                string outputFilePath = Path.Combine(inputDirectory, $"{inputFileName}_reversed.gif");

                using (var saveFileDialog = new SaveFileDialog
                {
                    Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                    Title = SteamGifCropper.Properties.Resources.FileDialog_SaveReversedGif ?? "Save reversed GIF as",
                    FileName = Path.GetFileName(outputFilePath)
                })
                {
                    if (saveFileDialog.ShowDialog() != DialogResult.OK) return;
                    outputFilePath = saveFileDialog.FileName;
                }

                await ReverseGif(mainForm, inputFilePath, outputFilePath);
            }
        }

        internal static async Task ReverseGif(GifToolMainForm mainForm, string inputFilePath, string outputFilePath)
        {
            SetStatusText(mainForm, Resources.Status_ReversingGif);
            mainForm.pBarTaskStatus.Visible = true;
            SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            mainForm.Enabled = false;
            // Moved into place at the end, so a failed run neither leaves a partial file nor destroys an existing one.
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputFilePath)), $"{Guid.NewGuid():N}.tmp.gif");
            try
            {
                try
                {
                    await ReverseWithFfmpeg(mainForm, inputFilePath, temp, (int)mainForm.numUpDownFramerate.Value);
                    File.Move(temp, outputFilePath, true);
                }
                catch (Exception ex)
                {
                    SetStatusText(mainForm, Resources.Status_FFmpegFallback);
                    try
                    {
                        await Task.Run(() => ReverseWithMagick(mainForm, inputFilePath, temp));
                        File.Move(temp, outputFilePath, true);
                    }
                    catch (Exception fallbackEx)
                    {
                        SetStatusText(mainForm, Resources.Status_Error);
                        WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                            string.Format(Resources.Error_GifReverseFailed, $"FFmpeg: {ex.Message}, ImageMagick: {fallbackEx.Message}"),
                            Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }

                SetProgressBar(mainForm.pBarTaskStatus, 100, 100);
                SetStatusText(mainForm, Resources.Status_GifReversed);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    Resources.Message_GifReversedSuccess + $"\n{outputFilePath}",
                    Resources.Title_Success, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                SetStatusText(mainForm, Resources.Status_Ready);
            }
        }

        private static async Task ReverseWithFfmpeg(GifToolMainForm mainForm, string inputFilePath, string outputFilePath,
            int targetFramerate)
        {
            TimeSpan totalDuration = (await FFProbe.AnalyseAsync(inputFilePath)).Duration;

            await using var input = File.OpenRead(inputFilePath);
            await using var output = File.Open(outputFilePath, FileMode.Create, FileAccess.Write);
            var processor = FFMpegArguments
                .FromPipeInput(new StreamPipeSource(input))
                .OutputToPipe(new StreamPipeSink(output), options =>
                {
                    options.ForceFormat("gif")
                           .WithCustomArgument($"-filter_complex \"{ReverseFilter(targetFramerate)}\"")
                           .WithFrameRate(targetFramerate);
                    ApplyThreadLimit(options);
                });
            if (totalDuration > TimeSpan.Zero)
            {
                processor = processor.NotifyOnPercentageProgress(
                    p => SetProgressBar(mainForm.pBarTaskStatus, (int)p, 100), totalDuration);
            }
            await RunFfmpeg(processor, CreateFfmpegCancellationToken());
        }
    }
}

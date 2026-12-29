using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        private static (int signX, int signY) GetDirectionSigns(ScrollDirection direction) => direction switch
        {
            ScrollDirection.Right => (1, 0),
            ScrollDirection.Left => (-1, 0),
            ScrollDirection.Down => (0, 1),
            ScrollDirection.Up => (0, -1),
            ScrollDirection.LeftUp => (-1, -1),
            ScrollDirection.LeftDown => (-1, 1),
            ScrollDirection.RightUp => (1, -1),
            ScrollDirection.RightDown => (1, 1),
            _ => (0, 0)
        };

        // Steps of (dx, dy) pixels needed to bring a width x height image back to its start.
        private static int StepsPerCycle(int dx, int dy, int width, int height)
        {
            int stepsX = dx != 0 ? (int)Math.Ceiling((double)width / Math.Abs(dx)) : 0;
            int stepsY = dy != 0 ? (int)Math.Ceiling((double)height / Math.Abs(dy)) : 0;
            return Math.Max(1, Math.Max(stepsX, stepsY));
        }

        // Adds a wrapped-around copy of `source`, shifted by (offsetX, offsetY).
        private static void AddScrolledFrame(MagickImageCollection result, IMagickImage<byte> source,
            int offsetX, int offsetY, int delayCs)
        {
            var frame = source.Clone();
            result.Add(frame);
            frame.Roll(offsetX, offsetY);
            frame.AnimationDelay = (uint)delayCs;
            frame.AnimationTicksPerSecond = 100;
            frame.GifDisposeMethod = GifDisposeMethod.Background;
        }

        // Returns false if the user declines the large-memory warning.
        public static bool ScrollStaticImage(string inputFilePath, string outputFilePath,
            ScrollDirection direction, int stepPixels, int durationSeconds, bool fullCycle, int moveCount, int targetFramerate,
            GifToolMainForm mainForm = null)
        {
            ImageInputValidator.ValidateImage(inputFilePath);
            using var source = LoadCoalesceWithProgress(mainForm, inputFilePath);
            var baseImage = source[0];
            int width = (int)baseImage.Width;
            int height = (int)baseImage.Height;
            int fps = GifTiming.ClampFps(targetFramerate);

            (int signX, int signY) = GetDirectionSigns(direction);
            int dx = signX * stepPixels;
            int dy = signY * stepPixels;

            int frames;
            if (durationSeconds > 0)
            {
                frames = durationSeconds * fps;
            }
            else if (fullCycle)
            {
                frames = StepsPerCycle(dx, dy, width, height);
            }
            else
            {
                frames = moveCount;
                if (dx != 0) frames = Math.Min(frames, width / Math.Abs(dx));
                if (dy != 0) frames = Math.Min(frames, height / Math.Abs(dy));
                frames = Math.Max(1, frames);
            }

            // Half the usual estimate: the source is a single image, so only the result is large.
            double estMb = EstimatePeakMemoryMB(frames, (uint)width, (uint)height) / 2;
            if (!ConfirmLargeMemory(mainForm, estMb, (uint)width, (uint)height, frames)) return false;

            using var result = new MagickImageCollection();
            SetStatusText(mainForm, Resources.Status_PreparingFrames);
            for (int i = 0; i < frames; i++)
            {
                var (x, y) = durationSeconds > 0
                    ? (signX * (int)Math.Round((double)width * i / frames), signY * (int)Math.Round((double)height * i / frames))
                    : (dx * i, dy * i);
                AddScrolledFrame(result, baseImage, x, y, GifTiming.FrameDelayCs(i, fps));
                UpdateFrameProgress(mainForm, i + 1, frames);
            }

            result[0].AnimationIterations = 0;
            OptimizeAndWriteWithProgress(mainForm, result, outputFilePath);
            return true;
        }

        // Scrolls a still image or an animated GIF, as chosen in the dialog.
        public static async Task ScrollStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new ScrollStaticImageDialog(true);
            if (dialog.ShowDialog() != DialogResult.OK)
                return;

            string inputPath = dialog.InputFilePath;
            ImageInputValidator.ValidateImage(inputPath);
            string outputPath = dialog.OutputFilePath;
            ScrollDirection direction = dialog.Direction;
            int step = dialog.StepPixels;
            int duration = dialog.DurationSeconds;
            int moveCount = dialog.MoveCount;
            bool fullCycle = dialog.FullCycle;
            bool autoDuration = dialog.AutoDuration;
            int targetFramerate = (int)mainForm.numUpDownFramerate.Value;

            mainForm.Enabled = false;
            try
            {
                mainForm.pBarTaskStatus.Visible = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                SetStatusText(mainForm, Resources.Status_Processing);

                bool completed = await Task.Run(() =>
                {
                    if (Path.GetExtension(inputPath).ToLowerInvariant() == ".gif")
                    {
                        return ScrollAnimatedGif(inputPath, outputPath, direction, step, duration, fullCycle, moveCount, mainForm, autoDuration);
                    }
                    return ScrollStaticImage(inputPath, outputPath, direction, step, duration, fullCycle, moveCount, targetFramerate, mainForm);
                });
                if (!completed) return;

                SetProgressBar(mainForm.pBarTaskStatus, mainForm.pBarTaskStatus.Maximum, mainForm.pBarTaskStatus.Maximum);
                SetStatusText(mainForm, Resources.Status_Done);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                Resources.Message_ProcessingComplete,
                                Resources.Title_Success,
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (MagickResourceLimitErrorException)
            {
                SetStatusText(mainForm, Resources.Status_Error);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                Resources.Error_CacheResourcesExhausted,
                                Resources.Title_Error,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                SetStatusText(mainForm, Resources.Status_Error);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                string.Format(Resources.Error_Occurred, ex.Message),
                                Resources.Title_Error,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                SetStatusText(mainForm, Resources.Status_Ready);
            }
        }

        // Both scroll buttons open the same dialog, which accepts either kind of input.
        public static Task ScrollAnimatedGif(GifToolMainForm mainForm) => ScrollStaticImage(mainForm);

        // Scrolls a playing GIF, then lets the rest of the footage play. With autoDuration the scroll lasts
        // exactly one pass of the GIF. Returns false if the user declines the large-memory warning.
        public static bool ScrollAnimatedGif(string inputFilePath, string outputFilePath,
            ScrollDirection direction, int stepPixels, int durationSeconds, bool fullCycle, int moveCount,
            GifToolMainForm mainForm, bool autoDuration = false)
        {
            ImageInputValidator.ValidateGif(inputFilePath);
            using var source = LoadCoalesceWithProgress(mainForm, inputFilePath);
            int width = (int)source[0].Width;
            int height = (int)source[0].Height;
            int[] delays = GetDelaysCs(source);

            (int signX, int signY) = GetDirectionSigns(direction);
            int dx = signX * stepPixels;
            int dy = signY * stepPixels;

            // The scroll covers this many source frames; the GIF loops underneath as needed.
            bool timed = autoDuration || durationSeconds > 0;
            int scrollFrames = 0;
            long scrollTime = 0;
            if (autoDuration)
            {
                scrollFrames = source.Count;
                scrollTime = delays.Sum();
            }
            else if (durationSeconds > 0)
            {
                while (scrollTime < durationSeconds * 100L)
                {
                    scrollTime += delays[scrollFrames % delays.Length];
                    scrollFrames++;
                }
            }
            else
            {
                scrollFrames = fullCycle ? StepsPerCycle(dx, dy, width, height) : moveCount;
            }

            // Then finish the current pass, or play one more if the scroll ended exactly at the GIF's end.
            int remaining = autoDuration ? 0 : source.Count - scrollFrames % source.Count;
            int totalFrames = scrollFrames + remaining;
            if (!ConfirmLargeCanvas(mainForm, totalFrames, (uint)width, (uint)height)) return false;

            using var result = new MagickImageCollection();
            SetStatusText(mainForm, Resources.Status_PreparingFrames);
            long elapsed = 0;
            int x = 0, y = 0;
            for (int i = 0; i < totalFrames; i++)
            {
                int index = i % source.Count;
                if (i < scrollFrames)
                {
                    elapsed += delays[index];
                    // A timed scroll reaches the full width/height, i.e. its starting point, on its last frame.
                    (x, y) = timed
                        ? (signX * (int)Math.Round((double)width * elapsed / scrollTime), signY * (int)Math.Round((double)height * elapsed / scrollTime))
                        : (dx * i, dy * i);
                }
                else if (fullCycle)
                {
                    (x, y) = (0, 0); // the cycle is complete
                }
                AddScrolledFrame(result, source[index], x, y, delays[index]);
                UpdateFrameProgress(mainForm, i + 1, totalFrames);
            }

            result[0].AnimationIterations = 0;
            OptimizeAndWriteWithProgress(mainForm, result, outputFilePath);
            return true;
        }
    }
}

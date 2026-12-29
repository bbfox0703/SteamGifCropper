using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        #region Slot Machine (拉霸) Methods

        // 766px slot-machine reveal for a STATIC image: each of the 5 Steam columns becomes a vertical
        // reel that wrap-scrolls its own slice, decelerates and locks left-to-right onto the image,
        // then the result is split into the 5 Steam parts.
        public static async Task SlotMachineStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new SlotMachineDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
                return;

            ImageInputValidator.ValidateImage(dialog.InputFilePath);
            await RunSlotMachine(mainForm, BuildSettings(dialog, false));
        }

        // Same slot-machine reveal but for an animated GIF: after the reels lock, the GIF plays through.
        public static async Task SlotMachineGif(GifToolMainForm mainForm)
        {
            using var dialog = new SlotMachineDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
                return;

            ImageInputValidator.ValidateGifOrWebp(dialog.InputFilePath);
            await RunSlotMachine(mainForm, BuildSettings(dialog, true));
        }

        internal static SlotMachineSettings BuildSettings(SlotMachineDialog dialog, bool isGif)
        {
            return new SlotMachineSettings
            {
                InputFilePath = dialog.InputFilePath,
                OutputFilePath = dialog.OutputFilePath,
                IsGif = isGif,
                DurationSeconds = dialog.DurationSeconds,
                StartSeconds = dialog.StartSeconds,
                DurationVariancePercent = dialog.DurationVariancePercent,
                Fps = dialog.Fps,
                Spins = dialog.Spins,
                SpinsVariancePercent = dialog.SpinsVariancePercent,
                BounceSeconds = dialog.BounceSeconds,
                TopToBottom = dialog.TopToBottom,
                HoldSeconds = dialog.HoldSeconds,
                PlayGifDuringSpin = dialog.PlayGifDuringSpin
            };
        }

        internal static async Task RunSlotMachine(GifToolMainForm mainForm, SlotMachineSettings settings)
        {
            mainForm.Enabled = false;
            SetProgressRange(mainForm, 0, 100);
            SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            SetProgressVisible(mainForm, true);

            bool canceled = false;
            try
            {
                // Build the full-width 766px slot-machine animation (heavy → background thread).
                // No auto-split: the output is a single 766px GIF so it can be chained with other
                // effects (grid mosaic, scroll, ...) and split with the main "Split GIF" button when
                // ready (that applies the 100px extension + 0x21 tail byte per part).
                await Task.Run(() =>
                {
                    using var source = LoadCoalesceWithProgress(mainForm, settings.InputFilePath);

                    // Auto-resize to 766px wide when the input isn't already a supported width.
                    uint width = source[0].Width;
                    if (!IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    var ranges = GetCropRanges(width);
                    int canvasHeight = (int)source[0].Height;

                    // Spin (at its longest) + bounce, then the GIF or the hold; "play during" keeps the GIF's
                    // own frames.
                    int outFrames = (settings.IsGif && settings.PlayGifDuringSpin)
                        ? source.Count
                        : SynthesisedFrameCount(settings.DurationSeconds * (1.0 + settings.DurationVariancePercent / 100.0)
                              + settings.BounceSeconds, settings.Fps)
                          + (settings.IsGif ? source.Count : SlotHoldFrames(settings));
                    if (!ConfirmLargeCanvas(mainForm, outFrames, width, (uint)canvasHeight))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildSlotMachineAnimation(mainForm, source, settings, ranges, canvasHeight);
                    OptimizeAndWriteWithProgress(mainForm, animation, settings.OutputFilePath);
                });

                if (!canceled)
                {
                    SetProgressBar(mainForm.pBarTaskStatus, 100, 100);
                    SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Done);
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                        SteamGifCropper.Properties.Resources.Message_ProcessingComplete,
                        SteamGifCropper.Properties.Resources.Title_Success,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Error);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    string.Format(SteamGifCropper.Properties.Resources.Error_Occurred, ex.Message),
                    SteamGifCropper.Properties.Resources.Title_Error,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Idle);
            }
        }

        // Builds the full-width spinning animation. Runs on a background thread; all UI updates go through the marshaled SetProgressBar/SetStatusText helpers.
        private static MagickImageCollection BuildSlotMachineAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, SlotMachineSettings settings,
            (int Start, int End)[] ranges, int canvasHeight)
        {
            int reelCount = ranges.Length;
            int spins = Math.Max(1, settings.Spins);

            // GIF length in seconds (caps spin time and drives the play-during-spin model).
            double gifSeconds = 0.0;
            double[] startSec = settings.IsGif ? FrameStartSeconds(source, out gifSeconds) : null;
            bool playDuring = settings.IsGif && settings.PlayGifDuringSpin;

            // "Play during spin": clamp the [start, duration] window (2dp) into the GIF and spin within
            // it (reels start at the window, lock before the GIF ends). "Spin then play"/static ignore
            // the start offset (the spin runs over a frozen/static frame, then the GIF plays).
            double windowStartSec = 0.0;
            double baseDuration = settings.DurationSeconds;
            double maxSpinSeconds;
            if (playDuring)
            {
                var (cs, cd) = GifEffectWindow.Clamp(settings.StartSeconds, settings.DurationSeconds, gifSeconds);
                windowStartSec = cs;
                baseDuration = cd;
                maxSpinSeconds = gifSeconds - windowStartSec; // a reel must lock before the GIF ends
            }
            else
            {
                maxSpinSeconds = (settings.IsGif && gifSeconds > 0.0) ? gifSeconds : double.MaxValue;
            }

            // Randomize each reel's stop time (seconds) and revolution count so which reel stops first
            // (and which spins longest) is non-deterministic.
            var rng = new Random();
            double[] reelStopSec = new double[reelCount];
            int[] reelSpins = new int[reelCount];
            for (int c = 0; c < reelCount; c++)
            {
                double durSec = SlotMachineGeometry.ApplyVariance(baseDuration, settings.DurationVariancePercent, rng.NextDouble());
                if (durSec > maxSpinSeconds) durSec = maxSpinSeconds;
                if (durSec < 0.1) durSec = 0.1;
                reelStopSec[c] = durSec;

                double spinVal = SlotMachineGeometry.ApplyVariance(spins, settings.SpinsVariancePercent, rng.NextDouble());
                reelSpins[c] = Math.Max(1, (int)Math.Round(spinVal));
            }

            if (playDuring)
            {
                return BuildSlotMachinePlayDuringSpin(mainForm, source, settings, ranges, canvasHeight, reelStopSec, reelSpins, startSec, gifSeconds, windowStartSec);
            }

            return BuildSlotMachineSpinThenLock(mainForm, source, settings, ranges, canvasHeight, reelStopSec, reelSpins);
        }

        private static int SlotHoldFrames(SlotMachineSettings settings) =>
            Math.Max(1, settings.HoldSeconds * GifTiming.ClampFps(settings.Fps));

        // `frame` with each reel scrolled to its position `t` frames into the spin. The gaps between the
        // reels keep the frame's own pixels.
        private static IMagickImage<byte> RenderReels(IMagickImage<byte> frame, (int Start, int End)[] ranges,
            int canvasHeight, int t, int[] reelStop, int[] reelSpins, int overshootFrames, bool topToBottom)
        {
            var canvas = frame.Clone();
            canvas.ResetPage();
            for (int c = 0; c < ranges.Length; c++)
            {
                int off = SlotMachineGeometry.ReelOffsetY(t, reelStop[c], reelSpins[c], canvasHeight, topToBottom, overshootFrames);
                RollRegion(canvas, frame, ranges[c].Start, 0, ranges[c].End - ranges[c].Start + 1, canvasHeight, 0, off);
            }
            return canvas;
        }

        // Reels spin over a frozen first frame (or the static image) and lock at their randomized times,
        // then either hold the result (static) or play the full GIF (gif "spin, then play").
        private static MagickImageCollection BuildSlotMachineSpinThenLock(GifToolMainForm mainForm,
            MagickImageCollection source, SlotMachineSettings settings,
            (int Start, int End)[] ranges, int canvasHeight, double[] reelStopSec, int[] reelSpins)
        {
            int fps = GifTiming.ClampFps(settings.Fps);
            int overshootFrames = Math.Max(0, (int)Math.Round(settings.BounceSeconds * fps));
            int[] reelStop = reelStopSec.Select(s => SynthesisedFrameCount(s, fps)).ToArray();

            // A static image holds the locked picture for a moment before the loop restarts: past the last
            // reel's lock RenderReels returns the plain picture.
            int frames = reelStop.Max() + overshootFrames + (settings.IsGif ? 0 : SlotHoldFrames(settings));

            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_SlotMachineBuilding, source, settings.IsGif, frames, fps,
                t => RenderReels(source[0], ranges, canvasHeight, t, reelStop, reelSpins, overshootFrames, settings.TopToBottom));
        }

        // GIF plays on its own timeline; the reels spin over the LIVE frames for the first part, then
        // lock and the GIF keeps playing. Output length == GIF length (the spin consumes its first part).
        private static MagickImageCollection BuildSlotMachinePlayDuringSpin(GifToolMainForm mainForm,
            MagickImageCollection source, SlotMachineSettings settings,
            (int Start, int End)[] ranges, int canvasHeight, double[] reelStopSec, int[] reelSpins,
            double[] startSec, double gifSeconds, double windowStartSec)
        {
            int n = source.Count;
            double gifFps = (gifSeconds > 0.0) ? n / gifSeconds : n;
            int overshootFrames = Math.Max(0, (int)Math.Round(settings.BounceSeconds * gifFps));

            // The spin begins at the (frame-snapped) window start; reels lock at window start + their own
            // randomized duration. Before startFrame the plain live GIF shows.
            int startFrame = GifEffectWindow.NearestFrameIndex(startSec, windowStartSec);
            int[] reelStop = reelStopSec.Select(s => Math.Max(1,
                GifEffectWindow.NearestFrameIndex(startSec, windowStartSec + s) - startFrame)).ToArray();

            return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_SlotMachineBuilding, source, i => i <= startFrame
                ? source[i].Clone()
                : RenderReels(source[i], ranges, canvasHeight, i - startFrame, reelStop, reelSpins, overshootFrames, settings.TopToBottom));
        }

        #endregion

    }
}

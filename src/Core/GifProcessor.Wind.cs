using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        #region Wind Sway (微/強風吹襲) Methods

        // Sway an image / GIF with travelling wind waves (1-3 gusts, or a single Nuclear blast that
        // reverses), like wind rolling over a wheat field. Output is a single full-width 766px GIF
        // (no auto-split), chainable; split with the main "Split GIF" button.
        public static async Task WindStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new WindDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunWind(mainForm, dialog.BuildSettings(false));
        }

        public static async Task WindGif(GifToolMainForm mainForm)
        {
            using var dialog = new WindDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunWind(mainForm, dialog.BuildSettings(true));
        }

        internal static async Task RunWind(GifToolMainForm mainForm, WindSettings settings)
        {
            mainForm.Enabled = false;
            SetProgressRange(mainForm, 0, 100);
            SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            SetProgressVisible(mainForm, true);

            bool canceled = false;
            try
            {
                await Task.Run(() =>
                {
                    using var source = LoadCoalesceWithProgress(mainForm, settings.InputFilePath);

                    // Auto-resize to 766px wide when not already a supported width (the wave geometry is
                    // expressed in this canvas) — unless the user opted to keep the original size.
                    uint width = source[0].Width;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    // Warn before running at a large native size (output frame count: wind-over-playback
                    // keeps the GIF length; frozen / static add the wind frames).
                    int outFrames = (settings.IsGif && settings.PlayGifDuringWind)
                        ? source.Count
                        : SynthesisedFrameCount(settings.DurationSeconds, settings.Fps) + (settings.IsGif ? source.Count : 0);
                    if (!ConfirmLargeCanvas(mainForm, Math.Max(source.Count, outFrames), width, source[0].Height))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildWindAnimation(mainForm, source, settings);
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

        // Dispatcher. GIF + "wind over playback": the GIF keeps playing its full length while the wind
        // is mixed onto the chosen [start, duration] window. Otherwise (static image, or GIF + "freeze
        // on frame 0"): wind over a single frozen frame, optionally followed by the full GIF.
        private static MagickImageCollection BuildWindAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, WindSettings settings)
        {
            WindGust[] gusts = settings.ResolveGusts();
            WindMedium medium = settings.ToMedium();

            if (settings.IsGif && settings.PlayGifDuringWind)
            {
                return BuildWindPlayAlong(mainForm, source, settings, gusts, medium);
            }

            return BuildWindFrozenThenPlay(mainForm, source, settings, gusts, medium);
        }

        // Output length == source GIF length, native frame timing preserved. The wind is mixed onto each
        // live frame whose native time falls in the [EffectStart, +Duration) window where a gust is
        // blowing; everything else (outside the window, or still frames inside it) passes through as the
        // plain GIF. e.g. a 15s clip with a 6s window at start 0 -> 6s of wind+video, then 9s plain.
        private static MagickImageCollection BuildWindPlayAlong(GifToolMainForm mainForm,
            MagickImageCollection source, WindSettings settings, WindGust[] gusts, WindMedium medium)
        {
            double[] startSec = FrameStartSeconds(source, out double gifSeconds);
            // Clamp the desired [start, duration] effect window to fit inside the clip (shared helper).
            var (winStart, winDur) = GifEffectWindow.Clamp(settings.EffectStartSeconds,
                Math.Max(0.1, settings.DurationSeconds), gifSeconds);

            return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_WindBuilding, source, i =>
            {
                double te = startSec[i] - winStart; // time within the effect window
                return te >= 0.0 && te < winDur && WindField.AnyGustActive(te, gusts)
                    ? WindRenderer.RenderFrame(source[i], te, gusts, medium)
                    : source[i].Clone();
            });
        }

        // Wind over a frozen frame 0 (or the static image) for `Duration` seconds at the chosen FPS. For
        // a GIF this is followed by the full source GIF played at its native timing (output length ==
        // Duration + GIF length); for a static image there is no play phase (output length == Duration).
        private static MagickImageCollection BuildWindFrozenThenPlay(GifToolMainForm mainForm,
            MagickImageCollection source, WindSettings settings, WindGust[] gusts, WindMedium medium)
        {
            double duration = settings.DurationSeconds > 0.0 ? settings.DurationSeconds : WindField.TotalSeconds(gusts);
            int fps = GifTiming.ClampFps(settings.Fps);

            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_WindBuilding, source, settings.IsGif,
                SynthesisedFrameCount(duration, fps), fps,
                f => WindRenderer.RenderFrame(source[0], (double)f / fps, gusts, medium));
        }

        #endregion
    }
}

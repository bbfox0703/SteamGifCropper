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
        #region Rain Overlay (下雨) Methods

        // Overlay a translucent rain layer (slanted streaks, optional wind + a "rain stops" fade-out) on
        // an image / GIF. Output is a single full-width 766px GIF (no auto-split), chainable; split with
        // the main "Split GIF" button.
        public static async Task RainStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new RainDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunRain(mainForm, dialog.BuildSettings(false));
        }

        public static async Task RainGif(GifToolMainForm mainForm)
        {
            using var dialog = new RainDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunRain(mainForm, dialog.BuildSettings(true));
        }

        internal static async Task RunRain(GifToolMainForm mainForm, RainSettings settings)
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

                    // Auto-resize to 766px wide when not already a supported width (rain density scales to
                    // this canvas) — unless the user opted to keep the original size.
                    uint width = source[0].Width;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    // Warn before running at a large native size (rain-over-playback keeps the GIF length;
                    // frozen / static add the rain frames).
                    int outFrames = (settings.IsGif && settings.PlayGifDuringRain)
                        ? source.Count
                        : SynthesisedFrameCount(settings.DurationSeconds, settings.Fps) + (settings.IsGif ? source.Count : 0);
                    if (!ConfirmLargeCanvas(mainForm, Math.Max(source.Count, outFrames), width, source[0].Height))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildRainAnimation(mainForm, source, settings);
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

        // Dispatcher. GIF + "rain over playback": the GIF keeps playing its full length while the rain is
        // overlaid on the chosen [start, duration] window. Otherwise (static image, or GIF + "freeze on
        // frame 0"): rain over a single frozen frame, optionally followed by the full GIF.
        private static MagickImageCollection BuildRainAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, RainSettings settings)
        {
            int w = (int)source[0].Width;
            int h = (int)source[0].Height;
            RainParams rain = settings.ToParams(w, h);

            if (settings.IsGif && settings.PlayGifDuringRain)
            {
                return BuildRainPlayAlong(mainForm, source, settings, rain);
            }

            return BuildRainFrozenThenPlay(mainForm, source, settings, rain);
        }

        // Output length == source GIF length, native frame timing preserved. Rain is drawn onto each live
        // frame whose native time falls in the [EffectStart, +Duration) window; frames outside the window
        // pass through as the plain GIF. The streaks move with absolute time, so the rain is continuous;
        // the optional fade-out empties the rain over the last FadeOutSeconds of the window.
        private static MagickImageCollection BuildRainPlayAlong(GifToolMainForm mainForm,
            MagickImageCollection source, RainSettings settings, RainParams rain)
        {
            int w = (int)source[0].Width;
            int h = (int)source[0].Height;
            double[] startSec = FrameStartSeconds(source, out double gifSeconds);
            var (winStart, winDur) = GifEffectWindow.Clamp(settings.EffectStartSeconds,
                Math.Max(0.1, settings.DurationSeconds), gifSeconds);

            return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_RainBuilding, source, i =>
            {
                double te = startSec[i] - winStart; // time within the effect window
                if (te < 0.0 || te >= winDur || !RainField.AnyRainActive(te, winDur, settings.FadeOut, settings.FadeOutSeconds))
                {
                    return source[i].Clone();
                }
                double alpha = RainField.FadeAlpha(te, winDur, settings.FadeOut, settings.FadeOutSeconds);
                return RainRenderer.RenderFrame(source[i], RainField.Streaks(startSec[i], w, h, rain), alpha);
            });
        }

        // Rain over a frozen frame 0 (or the static image) for `Duration` seconds at the chosen FPS. For a
        // GIF this is followed by the full source GIF played at its native timing (output length ==
        // Duration + GIF length); for a static image there is no play phase (output length == Duration).
        private static MagickImageCollection BuildRainFrozenThenPlay(GifToolMainForm mainForm,
            MagickImageCollection source, RainSettings settings, RainParams rain)
        {
            int w = (int)source[0].Width;
            int h = (int)source[0].Height;
            double duration = Math.Max(0.1, settings.DurationSeconds);
            int fps = GifTiming.ClampFps(settings.Fps);

            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_RainBuilding, source, settings.IsGif,
                SynthesisedFrameCount(duration, fps), fps, f =>
            {
                double t = (double)f / fps;
                double alpha = RainField.FadeAlpha(t, duration, settings.FadeOut, settings.FadeOutSeconds);
                return RainRenderer.RenderFrame(source[0], RainField.Streaks(t, w, h, rain), alpha);
            });
        }

        #endregion
    }
}

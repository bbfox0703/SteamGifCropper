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
        #region Water Ripple (水波紋) Methods

        // Drop up to 3 expanding damped ripples onto an image / GIF and refract the pixels through the
        // summed wave field (interference emerges from the sum; see RippleField). Output is a single
        // full-width 766px GIF (no auto-split), chainable; split with the main "Split GIF" button.
        public static async Task RippleStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new RippleDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunRipple(mainForm, dialog.BuildSettings(false));
        }

        public static async Task RippleGif(GifToolMainForm mainForm)
        {
            using var dialog = new RippleDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunRipple(mainForm, dialog.BuildSettings(true));
        }

        internal static async Task RunRipple(GifToolMainForm mainForm, RippleSettings settings)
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

                    // Auto-resize to 766px wide when not already a supported width (drop coordinates are
                    // expressed in this canvas) — unless the user opted to keep the original size.
                    uint width = source[0].Width;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    // Warn before running at a large native size (output frame count: ripple-over-playback
                    // keeps the GIF length; frozen / static add the ripple frames — sized by the effective
                    // duration, which auto-extends to cover drops landing after the set duration).
                    double sceneSeconds = RippleField.EffectiveDuration(
                        Math.Max(0.1, settings.DurationSeconds), settings.Drops.ToArray(), settings.ToMedium());
                    int outFrames = (settings.IsGif && settings.PlayGifDuringRipple)
                        ? source.Count
                        : SynthesisedFrameCount(sceneSeconds, settings.Fps) + (settings.IsGif ? source.Count : 0);
                    if (!ConfirmLargeCanvas(mainForm, Math.Max(source.Count, outFrames), width, source[0].Height))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildRippleAnimation(mainForm, source, settings);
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

        // Renders the ripple scene (duration x fps frames). Frozen: every frame refracts frame 0.
        // Play-along: each frame refracts the live GIF frame sampled at that scene time (looping). Runs on
        // a background thread; all UI updates go through the marshaled helpers.
        private static MagickImageCollection BuildRippleAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, RippleSettings settings)
        {
            RippleDrop[] drops = settings.Drops.ToArray();
            RippleMedium medium = settings.ToMedium();

            // GIF + "ripple over playback": keep the GIF playing its FULL length at its native timing; the
            // ripple is mixed onto the first `Duration` seconds, then the rest plays plain.
            if (settings.IsGif && settings.PlayGifDuringRipple)
            {
                return BuildRipplePlayAlong(mainForm, source, settings, drops, medium);
            }

            // Static image: ripple on the still frame for `Duration`. GIF + "freeze on frame 0": ripple on
            // a frozen frame 0 for `Duration`, then the full GIF plays (native timing).
            return BuildRippleFrozenThenPlay(mainForm, source, settings, drops, medium);
        }

        // Output length == source GIF length, native frame timing preserved (so playback duration is
        // unchanged). Each frame within [0, Duration) where a drop is active is refracted; everything else
        // (after the ripple window, or dead frames inside it) passes through as the plain GIF.
        private static MagickImageCollection BuildRipplePlayAlong(GifToolMainForm mainForm,
            MagickImageCollection source, RippleSettings settings, RippleDrop[] drops, RippleMedium medium)
        {
            // The mix window must reach every drop (start + lifetime), not just the dialog's Duration —
            // otherwise drops landing after the default 4s would silently never render.
            double duration = Math.Max(0.1, RippleField.EffectiveDuration(settings.DurationSeconds, drops, medium));
            double[] startSec = FrameStartSeconds(source, out _);

            return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_RippleBuilding, source, i =>
            {
                double t = startSec[i];
                return t < duration && RippleField.AnyDropActive(t, drops, medium)
                    ? RippleRenderer.RenderFrame(source[i], t, drops, medium)
                    : source[i].Clone();
            });
        }

        // Ripple over a frozen frame 0 (or the static image) for `Duration` seconds at the chosen FPS. For
        // a GIF this is followed by the full source GIF played at its native timing (output length ==
        // Duration + GIF length); for a static image there is no play phase (output length == Duration).
        private static MagickImageCollection BuildRippleFrozenThenPlay(GifToolMainForm mainForm,
            MagickImageCollection source, RippleSettings settings, RippleDrop[] drops, RippleMedium medium)
        {
            // The frozen scene must reach every drop (start + lifetime), not just the dialog's Duration —
            // a drop landing after the set duration would otherwise be silently cut off.
            double duration = RippleField.EffectiveDuration(Math.Max(0.0, settings.DurationSeconds), drops, medium);
            int fps = GifTiming.ClampFps(settings.Fps);

            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_RippleBuilding, source, settings.IsGif,
                SynthesisedFrameCount(duration, fps), fps,
                f => RippleRenderer.RenderFrame(source[0], (double)f / fps, drops, medium));
        }

        #endregion

    }
}

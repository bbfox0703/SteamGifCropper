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
        #region Water Fill (灌水 + 氣泡) Methods

        // Fill an image / GIF with rising water (refraction shimmer + lensing bubbles below the wavy
        // surface, nothing above it). Output is a single full-width 766px GIF (no auto-split), chainable.
        public static async Task WaterStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new WaterDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunWater(mainForm, dialog.BuildSettings(false));
        }

        public static async Task WaterGif(GifToolMainForm mainForm)
        {
            using var dialog = new WaterDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunWater(mainForm, dialog.BuildSettings(true));
        }

        internal static async Task RunWater(GifToolMainForm mainForm, WaterSettings settings)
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

                    uint width = source[0].Width;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    // Frozen-scene length matches BuildWaterFrozenThenPlay: extended to reach the (effective)
                    // full-level time when Start/Full lie beyond the set Duration.
                    double sceneSeconds = Math.Max(Math.Max(0.1, settings.DurationSeconds),
                        WaterField.EffectiveFull(settings.StartSeconds, settings.FullSeconds));
                    int outFrames = (settings.IsGif && settings.PlayGifDuringWater)
                        ? source.Count
                        : SynthesisedFrameCount(sceneSeconds, settings.Fps) + (settings.IsGif ? source.Count : 0);
                    if (!ConfirmLargeCanvas(mainForm, Math.Max(source.Count, outFrames), width, source[0].Height))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildWaterAnimation(mainForm, source, settings);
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

        private static MagickImageCollection BuildWaterAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, WaterSettings settings)
        {
            WaterParams water = settings.ToParams();

            if (settings.IsGif && settings.PlayGifDuringWater)
            {
                return BuildWaterPlayAlong(mainForm, source, settings, water);
            }
            return BuildWaterFrozenThenPlay(mainForm, source, settings, water);
        }

        // Output length == source GIF length, native timing. Water fills over the live frames between
        // StartSeconds and FullSeconds; before the start the frame passes through unchanged; once full it
        // stays full so the rest of the GIF plays fully submerged (the no-truncate invariant: the whole
        // clip still plays).
        private static MagickImageCollection BuildWaterPlayAlong(GifToolMainForm mainForm,
            MagickImageCollection source, WaterSettings settings, WaterParams water)
        {
            double[] startSec = FrameStartSeconds(source, out _);
            return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_WaterBuilding, source,
                i => RenderWaterFrame(source[i], startSec[i], settings, water));
        }

        // Water fills over a frozen frame 0 for `Duration` seconds at the chosen FPS, then (GIF) the full
        // source GIF plays, submerged for as long as the water is still up; a static image is just the
        // fill animation.
        private static MagickImageCollection BuildWaterFrozenThenPlay(GifToolMainForm mainForm,
            MagickImageCollection source, WaterSettings settings, WaterParams water)
        {
            // The fill phase must reach the full level — otherwise a Start/Full beyond the set Duration
            // would be silently cut off and no water would ever show.
            double duration = Math.Max(settings.DurationSeconds,
                WaterField.EffectiveFull(settings.StartSeconds, settings.FullSeconds));
            int fps = GifTiming.ClampFps(settings.Fps);
            int fillFrames = SynthesisedFrameCount(duration, fps);
            double fillSeconds = (double)fillFrames / fps;
            double[] startSec = FrameStartSeconds(source, out _);

            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_WaterBuilding, source, settings.IsGif, fillFrames, fps,
                f => RenderWaterFrame(source[0], (double)f / fps, settings, water),
                i => RenderWaterFrame(source[i], fillSeconds + startSec[i], settings, water));
        }

        // `frame` with the water as it stands `te` seconds into the scene (a plain copy before the water
        // starts and after it has faded out).
        private static IMagickImage<byte> RenderWaterFrame(IMagickImage<byte> frame, double te,
            WaterSettings settings, WaterParams water)
        {
            // Full must come after Start, or the fade-out (counted from Full) completes before the water
            // even starts and the whole effect is invisible.
            double fullSec = WaterField.EffectiveFull(settings.StartSeconds, settings.FullSeconds);
            double fill = WaterField.FillFrac(te, settings.StartSeconds, fullSec);
            double alpha = WaterField.EffectAlpha(te, fullSec, settings.FadeOutSeconds);
            return fill > 0.0 && alpha > 0.0
                ? WaterRenderer.RenderFrame(frame, frame, fill, te, water, alpha)
                : frame.Clone();
        }

        #endregion
    }
}

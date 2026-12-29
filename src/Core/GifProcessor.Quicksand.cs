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
        #region Quicksand (流沙) Methods

        // Entry points: slice a 766px image / GIF into N horizontal bands, then wrap-scroll each band
        // horizontally at its own speed (a viscous shear gradient — bottom/top/middle fastest), easing
        // out to land back on the original image (seamless loop). Output is a single full-width 766px
        // GIF (no auto-split), chainable with other effects; split with the main "Split GIF" button.
        public static async Task QuicksandStaticImage(GifToolMainForm mainForm)
        {
            using var dialog = new QuicksandDialog(false);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunQuicksand(mainForm, BuildQuicksandSettings(dialog, false));
        }

        public static async Task QuicksandGif(GifToolMainForm mainForm)
        {
            using var dialog = new QuicksandDialog(true);
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunQuicksand(mainForm, BuildQuicksandSettings(dialog, true));
        }

        internal static QuicksandSettings BuildQuicksandSettings(QuicksandDialog dialog, bool isGif)
        {
            return new QuicksandSettings
            {
                InputFilePath = dialog.InputFilePath,
                OutputFilePath = dialog.OutputFilePath,
                IsGif = isGif,
                Layers = dialog.Layers,
                DurationSeconds = dialog.DurationSeconds,
                StartSeconds = dialog.StartSeconds,
                Fps = dialog.Fps,
                MaxRevolutions = dialog.MaxRevolutions,
                MinRevolutions = dialog.MinRevolutions,
                FastBand = dialog.FastBand,
                Viscosity = dialog.Viscosity,
                FlowRight = dialog.FlowRight,
                Axis = dialog.Axis,
                PlayGifDuringFlow = dialog.PlayGifDuringFlow,
                KeepOriginalSize = dialog.KeepOriginalSize,
            };
        }

        internal static async Task RunQuicksand(GifToolMainForm mainForm, QuicksandSettings settings)
        {
            mainForm.Enabled = false;
            SetProgressRange(mainForm, 0, 100);
            SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            SetProgressVisible(mainForm, true);

            bool canceled = false;
            try
            {
                // Build the full-width flow animation (heavy → background thread). No auto-split: the
                // output is a single GIF so it can be chained with other effects and split later with the
                // main "Split GIF" button (which adds the 100px extension + 0x21 tail).
                await Task.Run(() =>
                {
                    using var source = LoadCoalesceWithProgress(mainForm, settings.InputFilePath);

                    // Auto-resize to 766px wide when the input isn't already a supported width — unless the
                    // user opted to keep the original size (general-purpose use, not Steam prep).
                    uint width = source[0].Width;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(width))
                    {
                        ResizeAllToWidthWithProgress(mainForm, source, SupportedWidth1);
                        width = source[0].Width;
                    }

                    int canvasHeight = (int)source[0].Height;

                    // Warn before running at a large native size (output frame count: play-during keeps
                    // the GIF length; flow-then-play / static add the flow frames).
                    int outFrames = (settings.IsGif && settings.PlayGifDuringFlow)
                        ? source.Count
                        : SynthesisedFrameCount(settings.DurationSeconds, settings.Fps) + (settings.IsGif ? source.Count : 0);
                    if (!ConfirmLargeCanvas(mainForm, Math.Max(source.Count, outFrames), width, (uint)canvasHeight))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildQuicksandAnimation(mainForm, source, settings, (int)width, canvasHeight);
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

        // Builds the full-width (canvasWidth × canvasHeight) quicksand animation. Runs on a background
        // thread; all UI updates go through the marshaled SetProgressBar/SetStatusText helpers. Mirrors
        // the slot machine's two GIF playback models (see BuildSlotMachine*). Frame 0 is the original
        // image (all bands aligned) and every path returns to it.
        private static MagickImageCollection BuildQuicksandAnimation(GifToolMainForm mainForm,
            MagickImageCollection source, QuicksandSettings settings, int canvasWidth, int canvasHeight)
        {
            // Horizontal flow slices the height into stacked rows; vertical slices the width into
            // side-by-side columns. bandTotal is the dimension the bands divide; wrapLength is the other
            // one, along which they scroll.
            bool vertical = settings.Axis == QuicksandFlowAxis.Vertical;
            int bandTotal = vertical ? canvasWidth : canvasHeight;
            int wrapLength = vertical ? canvasHeight : canvasWidth;
            int layers = Math.Clamp(settings.Layers, 1, bandTotal); // a band is at least 1px

            // Per-band bounds + whole-number revolution counts (the viscous shear gradient).
            var bands = new (int Start, int Size)[layers];
            int[] bandRevs = new int[layers];
            for (int b = 0; b < layers; b++)
            {
                bands[b] = QuicksandGeometry.BandBounds(b, layers, bandTotal);
                bandRevs[b] = QuicksandGeometry.BandRevolutions(b, layers, settings.MinRevolutions,
                    settings.MaxRevolutions, settings.FastBand, settings.Viscosity);
            }

            // `frame` with every band wrap-scrolled to its position at flow phase t (0 and 1 = aligned).
            IMagickImage<byte> RenderFlow(IMagickImage<byte> frame, double t)
            {
                var canvas = frame.Clone();
                canvas.ResetPage();
                for (int b = 0; b < layers; b++)
                {
                    int off = QuicksandGeometry.BandOffset(t, bandRevs[b], wrapLength, settings.FlowRight);
                    if (vertical) RollRegion(canvas, frame, bands[b].Start, 0, bands[b].Size, canvasHeight, 0, off);
                    else RollRegion(canvas, frame, 0, bands[b].Start, canvasWidth, bands[b].Size, off, 0);
                }
                return canvas;
            }

            // GIF + "play during flow": the flow is mixed onto the LIVE frames inside the [start, duration]
            // window (clamped to the clip and snapped to frames, so it always returns to aligned), and the
            // GIF keeps playing. Output length == GIF length (like slot machine "play during spin").
            if (settings.IsGif && settings.PlayGifDuringFlow)
            {
                double[] startSec = FrameStartSeconds(source, out double gifSeconds);
                var (startFrame, endFrame) = GifEffectWindow.ResolveFrames(startSec, gifSeconds,
                    settings.StartSeconds, settings.DurationSeconds);
                return BuildPlayAlong(mainForm, SteamGifCropper.Properties.Resources.Status_QuicksandBuilding, source,
                    i => RenderFlow(source[i], GifEffectWindow.FramePhase(i, startFrame, endFrame)));
            }

            // Static image: flow over the single frame (loops, length == Duration). GIF + "flow, then
            // play": flow over a frozen frame 0, THEN the full GIF plays from frame 0 (output length ==
            // Duration + GIF length, like slot machine "spin, then play").
            int flowFrames = SynthesisedFrameCount(settings.DurationSeconds, settings.Fps);
            return BuildEffectThenPlay(mainForm, SteamGifCropper.Properties.Resources.Status_QuicksandBuilding, source, settings.IsGif, flowFrames,
                settings.Fps, f => RenderFlow(source[0], (double)f / flowFrames));
        }

        #endregion

    }
}

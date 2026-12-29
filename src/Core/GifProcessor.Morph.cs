using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        #region A->B Morph Transition (疊圖轉換) Methods

        // Morph one clip into another: A plays for PreRoll seconds, then A morphs into B over MorphSeconds
        // (A is fully gone by the end and its leftover is discarded), then B's remaining footage plays to
        // the end. Two morph styles: raindrop-spread reveal and tile-flip. Output is a single full-width
        // 766px GIF (no auto-split), chainable; split with the main "Split GIF" button.
        public static async Task MorphTransition(GifToolMainForm mainForm)
        {
            using var dialog = new MorphTransitionDialog();
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
            {
                return;
            }
            await RunMorph(mainForm, dialog.BuildSettings());
        }

        internal static async Task RunMorph(GifToolMainForm mainForm, MorphSettings settings)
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
                    using var aSrc = LoadCoalesceWithProgress(mainForm, settings.InputAPath);

                    // Target canvas: A's size, or fit A to 766px wide when its width isn't a supported one.
                    uint aw = aSrc[0].Width;
                    uint ah = aSrc[0].Height;
                    if (!settings.KeepOriginalSize && !IsValidCanvasWidth(aw))
                    {
                        ResizeAllToWidthWithProgress(mainForm, aSrc, SupportedWidth1);
                        aw = aSrc[0].Width;
                        ah = aSrc[0].Height;
                    }
                    int targetW = (int)aw;
                    int targetH = (int)ah;

                    using var bFit = LoadFitted(mainForm, settings.InputBPath, targetW, targetH);

                    var timeline = MorphTimeline.Build(DelaysCs(aSrc), DelaysCs(bFit),
                        settings.PreRollSeconds, settings.MorphSeconds, settings.Fps);

                    // Three collections are alive at once: A, B and the output.
                    double estMb = EstimatePeakMemoryMB(aSrc.Count + bFit.Count + timeline.Count, aw, ah) / 2.0;
                    if (!ConfirmLargeMemory(mainForm, estMb, aw, ah, timeline.Count))
                    {
                        canceled = true;
                        return;
                    }

                    using var animation = BuildMorph(mainForm, aSrc, bFit, timeline, targetW, targetH, settings);
                    OptimizeAndWriteWithProgress(mainForm, animation, settings.OutputPath);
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

        private static int[] DelaysCs(MagickImageCollection frames) =>
            frames.Select(f => (int)f.AnimationDelay).ToArray();

        // Loads B fitted onto A's canvas so the morph blends pixel-for-pixel. The full-size original is
        // released before the morph starts.
        private static MagickImageCollection LoadFitted(GifToolMainForm mainForm, string path, int targetW, int targetH)
        {
            using var source = LoadCoalesceWithProgress(mainForm, path);
            return BuildFrames(mainForm, SteamGifCropper.Properties.Resources.Status_PreparingFrames, source.Count,
                i => (FitToCanvas(source[i], targetW, targetH), (int)source[i].AnimationDelay));
        }

        // Scale `src` to fit a targetW x targetH canvas (preserve aspect), centred on transparent.
        // Returns a new image exactly targetW x targetH.
        private static MagickImage FitToCanvas(IMagickImage<byte> src, int targetW, int targetH)
        {
            var scaled = (MagickImage)src.Clone();
            scaled.ResetPage();
            if ((int)scaled.Width != targetW || (int)scaled.Height != targetH)
            {
                scaled.Resize(new MagickGeometry((uint)targetW, (uint)targetH) { IgnoreAspectRatio = false });
            }
            if ((int)scaled.Width == targetW && (int)scaled.Height == targetH)
            {
                return scaled;
            }

            var canvas = new MagickImage(MagickColors.Transparent, (uint)targetW, (uint)targetH);
            int x = (targetW - (int)scaled.Width) / 2;
            int y = (targetH - (int)scaled.Height) / 2;
            canvas.Composite(scaled, x, y, CompositeOperator.Over);
            canvas.ResetPage();
            scaled.Dispose();
            return canvas;
        }

        private static MagickImageCollection BuildMorph(GifToolMainForm mainForm,
            MagickImageCollection aSrc, MagickImageCollection bFit, List<MorphFrame> timeline,
            int targetW, int targetH, MorphSettings settings)
        {
            RaindropSeed[] drops = settings.Style == MorphStyle.RaindropReveal
                ? RaindropRevealField.BuildDrops(settings, targetW, targetH)
                : null;
            TileGrid grid = (settings.Style == MorphStyle.TileFlip || settings.Style == MorphStyle.Jigsaw)
                ? TileFlipGeometry.ComputeGrid(targetW, targetH, settings.Divisions)
                : default;
            SpotlightParams spot = settings.Style == MorphStyle.Spotlight
                ? settings.ToSpotlightParams()
                : default;
            BrickParams brick = settings.Style == MorphStyle.Brick
                ? settings.ToBrickParams()
                : default;
            WaterParams water = settings.Style == MorphStyle.WaterFill
                ? settings.ToWaterParams()
                : default;

            double morphSeconds = timeline.Where(f => f.IndexA >= 0 && f.IndexB >= 0).Sum(f => f.DelayCs) / 100.0;

            return BuildFrames(mainForm, SteamGifCropper.Properties.Resources.Status_MorphBuilding, timeline.Count,
                i => (RenderFrame(timeline[i]), timeline[i].DelayCs));

            IMagickImage<byte> RenderFrame(MorphFrame f)
            {
                if (f.IndexB < 0) return aSrc[f.IndexA].Clone();
                if (f.IndexA < 0) return bFit[f.IndexB].Clone();

                var a = aSrc[f.IndexA];
                var b = bFit[f.IndexB];
                double t = f.Progress;
                switch (settings.Style)
                {
                    case MorphStyle.TileFlip:
                        return TileFlipRenderer.RenderFrame(a, b, t, grid, settings);
                    case MorphStyle.Spotlight:
                        return SpotlightRenderer.RenderFrame(a, b, t, morphSeconds, spot);
                    case MorphStyle.Jigsaw:
                        return JigsawRenderer.RenderFrame(a, b, t, grid, settings);
                    case MorphStyle.Brick:
                        return BrickRenderer.RenderFrame(a, b, t, brick);
                    case MorphStyle.WaterFill:
                        // Fill rises over the morph window (t); the elapsed seconds animate the bubbles.
                        return WaterRenderer.RenderFrame(a, b, t, f.ElapsedSeconds, water);
                    default:
                        return RaindropRevealRenderer.RenderFrame(a, b, t, drops, settings.SoftEdge);
                }
            }
        }

        #endregion
    }
}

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
        // Overlay at a fixed position. By default the output follows the base's frames and the overlay is
        // looked up by time; with resampleBase it follows the overlay's frames instead. Either way the
        // whole base is played.
        internal static void ProcessStaticOverlay(GifToolMainForm mainForm, MagickImageCollection baseCollection,
            MagickImageCollection overlayCollection, MagickImageCollection resultCollection,
            int offsetX, int offsetY, bool resampleBase)
        {
            int[] baseDelays = GetDelaysCs(baseCollection);
            int[] overlayDelays = GetDelaysCs(overlayCollection);
            int elapsed = 0;

            // A still overlay has no frame rate to follow.
            if (resampleBase && overlayDelays.Length > 1)
            {
                int total = Math.Max(baseDelays.Sum(), overlayDelays.Sum());
                for (int i = 0; elapsed < total; i++)
                {
                    int overlayIndex = i % overlayDelays.Length;
                    int remaining = total - elapsed;
                    int delay = overlayDelays[overlayIndex];
                    // End exactly with the footage, without leaving a last frame too short to display.
                    if (remaining - delay < GifTiming.MinDelayCs) delay = remaining;

                    AddOverlaidFrame(resultCollection, baseCollection[GifTiming.FrameIndexAt(baseDelays, elapsed)],
                        overlayCollection[overlayIndex], offsetX, offsetY, delay);
                    elapsed += delay;
                    UpdateFrameProgress(mainForm, elapsed, total);
                }
            }
            else
            {
                for (int i = 0; i < baseDelays.Length; i++)
                {
                    AddOverlaidFrame(resultCollection, baseCollection[i],
                        overlayCollection[GifTiming.FrameIndexAt(overlayDelays, elapsed)], offsetX, offsetY, baseDelays[i]);
                    elapsed += baseDelays[i];
                    UpdateFrameProgress(mainForm, i + 1, baseDelays.Length);
                }
            }
        }

        // Overlay that moves one step per base frame from (startX, startY). After moveCount positions it
        // rests where it is while the base plays on; the base loops if there are more moves than frames.
        internal static void ProcessMovingOverlay(GifToolMainForm mainForm, MagickImageCollection baseCollection,
            MagickImageCollection overlayCollection, MagickImageCollection resultCollection,
            ScrollDirection direction, int stepPixels, int moveCount, bool infiniteMovement,
            int startX, int startY)
        {
            (int signX, int signY) = GetDirectionSigns(direction);
            int[] baseDelays = GetDelaysCs(baseCollection);
            int[] overlayDelays = GetDelaysCs(overlayCollection);
            int moves = infiniteMovement ? baseDelays.Length : Math.Max(1, moveCount);
            int totalFrames = Math.Max(baseDelays.Length, moves);
            long elapsed = 0;

            for (int frame = 0; frame < totalFrames; frame++)
            {
                int baseIndex = frame % baseDelays.Length;
                int distance = stepPixels * Math.Min(frame, moves - 1);
                AddOverlaidFrame(resultCollection, baseCollection[baseIndex],
                    overlayCollection[GifTiming.FrameIndexAt(overlayDelays, elapsed)],
                    startX + signX * distance, startY + signY * distance, baseDelays[baseIndex]);
                elapsed += baseDelays[baseIndex];
                UpdateFrameProgress(mainForm, frame + 1, totalFrames);
            }
        }

        // Parts of the overlay outside the base are clipped by Composite.
        private static void AddOverlaidFrame(MagickImageCollection result, IMagickImage<byte> baseFrame,
            IMagickImage<byte> overlayFrame, int x, int y, int delayCs)
        {
            var frame = baseFrame.Clone();
            result.Add(frame);
            frame.Composite(overlayFrame, x, y, CompositeOperator.Over);
            frame.AnimationDelay = (uint)delayCs;
            frame.AnimationTicksPerSecond = 100;
            frame.GifDisposeMethod = GifDisposeMethod.Background;
        }

        public static async Task OverlayGif(GifToolMainForm mainForm)
        {
            using var dialog = new OverlayGifDialog();
            if (dialog.ShowDialog(mainForm) != DialogResult.OK)
                return;

            string basePath = dialog.BaseGifPath;
            string overlayPath = dialog.OverlayGifPath;
            string outputPath = dialog.OutputGifPath;
            ImageInputValidator.ValidateGif(basePath);
            ImageInputValidator.ValidateGif(overlayPath);
            bool resampleBase = dialog.ResampleBaseFrames;

            // Capture every dialog value on the UI thread; the dialog is a control and must not be
            // touched from the background worker.
            bool useStaticOverlay = dialog.UseStaticOverlay;
            int staticOverlayX = dialog.StaticOverlayX;
            int staticOverlayY = dialog.StaticOverlayY;
            var movementDirection = dialog.MovementDirection;
            int stepPixels = dialog.StepPixels;
            int moveCount = dialog.MoveCount;
            bool infiniteMovement = dialog.InfiniteMovement;

            await RunOverlay(mainForm, basePath, overlayPath, outputPath, (baseCollection, overlayCollection, resultCollection) =>
            {
                if (useStaticOverlay)
                {
                    ProcessStaticOverlay(mainForm, baseCollection, overlayCollection, resultCollection,
                        staticOverlayX, staticOverlayY, resampleBase);
                }
                else
                {
                    ProcessMovingOverlay(mainForm, baseCollection, overlayCollection, resultCollection,
                        movementDirection, stepPixels, moveCount, infiniteMovement, staticOverlayX, staticOverlayY);
                }
            });
        }

        // `compose` fills the result (third collection) from the base and the overlay, on a background thread.
        internal static async Task RunOverlay(GifToolMainForm mainForm, string basePath, string overlayPath, string outputPath,
            Action<MagickImageCollection, MagickImageCollection, MagickImageCollection> compose)
        {
            mainForm.Enabled = false;
            SetProgressRange(mainForm, 0, 100);
            SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
            try
            {
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Loading);

                await Task.Run(() =>
                {
                    using var baseCollection = LoadCoalesceWithProgress(mainForm, basePath);
                    using var overlayCollection = LoadCoalesceWithProgress(mainForm, overlayPath);
                    using var resultCollection = new MagickImageCollection();

                    compose(baseCollection, overlayCollection, resultCollection);

                    RunMagickWithProgress(mainForm, resultCollection,
                        SteamGifCropper.Properties.Resources.Status_MappingSharedPalette, () => resultCollection.Quantize());
                    OptimizeAndWriteWithProgress(mainForm, resultCollection, outputPath);
                });

                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Done);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    SteamGifCropper.Properties.Resources.Message_OverlayComplete,
                    SteamGifCropper.Properties.Resources.Title_Success,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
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

    }
}

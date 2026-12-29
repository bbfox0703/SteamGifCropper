using ImageMagick;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        public static async Task MergeMultipleGifs(List<string> gifPaths, string outputPath, GifToolMainForm mainForm)
        {
            if (gifPaths == null || gifPaths.Count < 2 || gifPaths.Count > 5)
            {
                throw new ArgumentException(Resources.Message_GifFileCount);
            }

            // Validate source files and destination path
            SetStatusText(mainForm, Resources.Status_Loading);
            ImageInputValidator.ValidateGifs(gifPaths);
            foreach (string gifPath in gifPaths)
            {
                if (!File.Exists(gifPath))
                {
                    throw new FileNotFoundException(string.Format(Resources.Error_FileNotFound, Path.GetFileName(gifPath)));
                }
            }

            var outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            {
                try
                {
                    Directory.CreateDirectory(outputDir);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"{Resources.MergeDialog_CannotCreateDir} {ex.Message}", ex);
                }
            }

            var clips = new List<MagickImageCollection>();
            mainForm.Enabled = false;
            try
            {
                bool merged = await Task.Run(() =>
                {
                    foreach (string gifPath in gifPaths)
                    {
                        clips.Add(LoadCoalesceWithProgress(mainForm, gifPath));
                    }
                    return MergeSideBySide(mainForm, clips, outputPath);
                });
                if (!merged)
                {
                    SetStatusText(mainForm, Resources.Status_Idle);
                    return;
                }

                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    string.Format(Resources.Message_GifMergeComplete, outputPath),
                    Resources.Title_Success, MessageBoxButtons.OK, MessageBoxIcon.Information);
                SetStatusText(mainForm, Resources.Status_Done);
            }
            catch (Exception ex)
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm, string.Format(Resources.Error_Occurred, ex.Message),
                    Resources.Title_MergeGifError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatusText(mainForm, Resources.Status_Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                foreach (var clip in clips) clip.Dispose();
            }
        }

        // Places the clips left to right, each playing at its own speed, and saves the result. The merged
        // animation lasts as long as the shortest clip. The clips are disposed as soon as they have been
        // composited, so they do not take up memory during the palette and save phases.
        // Returns false if the user declines the large-memory warning.
        private static bool MergeSideBySide(GifToolMainForm mainForm, List<MagickImageCollection> clips, string outputPath)
        {
            var steps = GifTiming.AlignClips(clips.Select(GetDelaysCs).ToList());
            uint width = (uint)clips.Sum(c => (long)c[0].Width);
            uint height = clips.Max(c => c[0].Height);

            // Every source frame and the full result are in memory at the same time (4 bytes/px).
            double bytes = clips.Sum(c => (double)c.Count * c[0].Width * c[0].Height * 4.0)
                         + (double)steps.Count * width * height * 4.0;
            if (!ConfirmLargeMemory(mainForm, bytes / (1024.0 * 1024.0), width, height, steps.Count)) return false;

            using var merged = new MagickImageCollection();
            SetStatusText(mainForm, Resources.Message_MergingGifs);
            foreach (var (delayCs, frameIndices) in steps)
            {
                var canvas = new MagickImage(MagickColors.Transparent, width, height)
                {
                    AnimationDelay = (uint)delayCs,
                    AnimationTicksPerSecond = 100,
                    GifDisposeMethod = GifDisposeMethod.Background
                };
                merged.Add(canvas);

                int x = 0;
                for (int i = 0; i < clips.Count; i++)
                {
                    canvas.Composite(clips[i][frameIndices[i]], x, 0, CompositeOperator.Over);
                    x += (int)clips[i][0].Width;
                }
                UpdateFrameProgress(mainForm, merged.Count, steps.Count);
            }
            foreach (var clip in clips) clip.Dispose();

            QuantizeToSharedPalette(mainForm, merged);
            OptimizeAndWriteWithProgress(mainForm, merged, outputPath);
            return true;
        }

        private static int[] GetDelaysCs(MagickImageCollection collection) =>
            GifTiming.ToCentiseconds(collection
                .Select(f => ((long)f.AnimationDelay, (int)f.AnimationTicksPerSecond)).ToArray());

        // ColorSpace.sRGB matters: in ImageMagick "RGB" means LINEAR RGB, which darkens the output.
        private static QuantizeSettings CreatePaletteSettings(uint colors = 256) => new QuantizeSettings
        {
            Colors = colors,
            ColorSpace = ColorSpace.sRGB,
            DitherMethod = DitherMethod.FloydSteinberg
        };

        // Builds one 256-colour palette from ALL frames, so different source palettes fuse without distortion.
        private static void QuantizeToSharedPalette(GifToolMainForm mainForm, MagickImageCollection collection)
        {
            RunMagickWithProgress(mainForm, collection, Resources.Status_MappingSharedPalette,
                () => collection.Quantize(CreatePaletteSettings()));
        }
    }
}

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
        // Column widths of the five sources; they add up to the 766px showcase width.
        private static readonly uint[] FiveGifWidths = { 153, 153, 154, 153, 153 };

        public static async Task MergeAndSplitFiveGifs(GifToolMainForm mainForm, List<string> gifFiles)
        {
            if (gifFiles == null || gifFiles.Count != 5)
            {
                return; // Invalid input
            }

            ImageInputValidator.ValidateGifs(gifFiles);

            // Validate all source files exist
            foreach (string gifPath in gifFiles)
            {
                if (!File.Exists(gifPath))
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                        string.Format(Resources.MergeDialog_FileNotFound, Path.GetFileName(gifPath)),
                        Resources.Title_Error,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            var clips = new List<MagickImageCollection>();
            var gifsicle = CaptureGifsicleSnapshot(mainForm);
            mainForm.Enabled = false;
            try
            {
                SetProgressRange(mainForm, 0, 100);
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                SetStatusText(mainForm, Resources.Status_ValidatingProcessing);

                string mergedFilePath = GetUnusedPath(GenerateOutputPath(gifFiles[0], "_merged"));
                int mergedHeight = 0;
                bool merged = await Task.Run(() =>
                {
                    for (int i = 0; i < FiveGifWidths.Length; i++)
                    {
                        // Shrink each source before loading the next, to keep the memory peak low.
                        clips.Add(LoadCoalesceWithProgress(mainForm, gifFiles[i]));
                        ResizeAllToWidthWithProgress(mainForm, clips[i], FiveGifWidths[i]);
                    }
                    mergedHeight = clips.Max(c => (int)c[0].Height);
                    return MergeSideBySide(mainForm, clips, mergedFilePath);
                });
                if (!merged)
                {
                    SetStatusText(mainForm, Resources.Status_Idle);
                    return;
                }

                // SplitGif adds the Steam height extension itself. The merged file is kept.
                await SplitGif(mergedFilePath, mainForm, GetCropRanges(SupportedWidth1), mergedHeight, gifsicle);

                SetProgressBar(mainForm.pBarTaskStatus, 100, 100);
                SetStatusText(mainForm, Resources.MergeFiveGif_Success);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    Resources.Message_FiveGifMergeComplete,
                    Resources.Title_Success,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                SetStatusText(mainForm, Resources.MergeFiveGif_Error);
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                    string.Format(Resources.Error_Processing, ex.Message),
                    Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                foreach (var clip in clips) clip.Dispose();
            }
        }

        // The user never chose this output name, so an existing file (perhaps one of the sources) must
        // not be overwritten: append _2, _3, ... until the name is free.
        private static string GetUnusedPath(string path)
        {
            string candidate = path;
            for (int n = 2; File.Exists(candidate); n++)
            {
                candidate = GenerateOutputPath(path, $"_{n}");
            }
            return candidate;
        }
    }
}

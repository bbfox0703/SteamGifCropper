using FFMpegCore;
using FFMpegCore.Exceptions;
using FFMpegCore.Pipes;
using ImageMagick;
using ImageMagick.Drawing;
using SteamGifCropper;
using SteamGifCropper.Properties;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public static partial class GifProcessor
    {
        internal static void ModifyGifFile(string filePath, int adjustedHeight)
        {
            try
            {
                byte[] fileData = File.ReadAllBytes(filePath);
                if (fileData.Length < 10)
                {
                    throw new InvalidOperationException(string.Format(SteamGifCropper.Properties.Resources.Error_InvalidFileFormat, filePath, "GIF"));
                }

                // Modify tail byte from 0x3B to 0x21
                fileData[fileData.Length - 1] = SteamTrailer;

                // Update height bytes
                ushort heightValue = (ushort)adjustedHeight;
                fileData[8] = (byte)(heightValue & 0xFF);
                fileData[9] = (byte)((heightValue >> 8) & 0xFF);

                File.WriteAllBytes(filePath, fileData);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(string.Format(SteamGifCropper.Properties.Resources.Error_ProcessingFile, filePath, ex.Message), ex);
            }
        }

        // Accepts a GIF or a still image (PNG/JPEG/BMP/WebP/HEIC/...). A still image loads as a
        // single-frame collection, so it resizes and writes out as a single-frame 766px GIF.
        public static void ResizeGifTo766(string inputFilePath, string outputFilePath, GifToolMainForm mainForm = null)
        {
            ImageInputValidator.ValidateImage(inputFilePath);
            using var collection = LoadCoalesceWithProgress(mainForm, inputFilePath);
            ResizeAllToWidthWithProgress(mainForm, collection, SupportedWidth1);
            OptimizeAndWriteWithProgress(mainForm, collection, outputFilePath);
        }

        public static async Task ResizeGifTo766(GifToolMainForm mainForm)
        {
            using (var openFileDialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_ImageAndGifFilter,
                Title = SteamGifCropper.Properties.Resources.FileDialog_SelectGifResize
            })
            {
                if (openFileDialog.ShowDialog() != DialogResult.OK) return;

                string inputFilePath = openFileDialog.FileName;
                ImageInputValidator.ValidateImage(inputFilePath);
                // Always emit a 766px GIF (single-frame for a still image) so the result feeds the
                // GIF-only tools (grid mosaic, split, ...) and the 766px pipeline regardless of input.
                string outputFilePath = Path.Combine(
                    Path.GetDirectoryName(inputFilePath),
                    Path.GetFileNameWithoutExtension(inputFilePath) + "_766px.gif");

                mainForm.Enabled = false;
                try
                {
                    SetProgressRange(mainForm, 0, 100);
                    SetProgressBar(mainForm.pBarTaskStatus, 0, 100);
                    SetProgressVisible(mainForm, true);
                    SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Loading);

                    await Task.Run(() => ResizeGifTo766(inputFilePath, outputFilePath, mainForm));

                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                    string.Format(SteamGifCropper.Properties.Resources.Message_ResizeComplete,
                                                  Path.GetFileName(outputFilePath)),
                                    SteamGifCropper.Properties.Resources.Title_Success, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                    string.Format(SteamGifCropper.Properties.Resources.Error_ResizeFailed, ex.Message),
                                    SteamGifCropper.Properties.Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
}

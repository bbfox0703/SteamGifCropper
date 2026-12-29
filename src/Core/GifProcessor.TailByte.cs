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
        private const byte GifTrailer = 0x3B;
        private const byte SteamTrailer = 0x21; // what Steam-ready parts end with

        internal static string GenerateOutputPath(string inputPath, string suffix)
        {
            string directory = Path.GetDirectoryName(inputPath);
            string fileName = Path.GetFileNameWithoutExtension(inputPath);
            string extension = Path.GetExtension(inputPath);
            return Path.Combine(directory, $"{fileName}{suffix}{extension}");
        }
        public static void RestoreTailByteForMultipleGifs(GifToolMainForm mainForm)
        {
            using (var openFileDialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.FileDialog_SelectGifRestore,
                Multiselect = true
            })
            {
                if (openFileDialog.ShowDialog() != DialogResult.OK) return;

                string[] selectedFiles = openFileDialog.FileNames;
                ImageInputValidator.ValidateGifs(selectedFiles);
                int processedCount = 0;
                int skippedCount = 0;

                mainForm.Enabled = false;
                try
                {
                    SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_RestoringTailBytes);
                    SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                    mainForm.pBarTaskStatus.Maximum = 100;
                    mainForm.pBarTaskStatus.Visible = true;

                    int progress = 0;
                    foreach (string filePath in selectedFiles)
                    {
                        try
                        {
                            if (RestoreGifTailByte(filePath))
                            {
                                processedCount++;
                            }
                            else
                            {
                                skippedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                string.Format(SteamGifCropper.Properties.Resources.Error_ProcessingFile,
                                              Path.GetFileName(filePath), ex.Message),
                                SteamGifCropper.Properties.Resources.Title_FileProcessingError,
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            skippedCount++;
                        }

                        progress++;
                        SetProgressBar(mainForm.pBarTaskStatus, progress, selectedFiles.Length);
                        if (progress % ProgressUpdateInterval == 0 || progress == selectedFiles.Length)
                        {
                            SetStatusText(mainForm, string.Format(
                                SteamGifCropper.Properties.Resources.Status_RestoringTailBytesProgress,
                                progress, selectedFiles.Length, Path.GetFileName(filePath)));
                        }
                    }

                    string resultMessage = string.Format(
                        SteamGifCropper.Properties.Resources.Message_RestorationComplete,
                        processedCount, skippedCount);

                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                    resultMessage,
                                    SteamGifCropper.Properties.Resources.Title_TailByteRestoration,
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(mainForm,
                                  string.Format(SteamGifCropper.Properties.Resources.Error_Occurred, ex.Message),
                                  SteamGifCropper.Properties.Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    mainForm.Enabled = true;
                    SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                    //mainForm.pBarTaskStatus.Visible = false;
                    SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Ready);
                }
            }
        }

        internal static bool RestoreGifTailByte(string filePath)
        {
            try
            {
                return ReplaceLastByte(filePath, SteamTrailer, GifTrailer);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(string.Format(Resources.Error_ProcessingFile, filePath, ex.Message), ex);
            }
        }

        public static void WriteTailByteForMultipleGifs(GifToolMainForm mainForm)
        {
            using (var openFileDialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.FileDialog_SelectGifFiles,
                Multiselect = true
            })
            {
                if (openFileDialog.ShowDialog() != DialogResult.OK) return;

                WriteTailByteForMultipleGifs(mainForm, openFileDialog.FileNames);
            }
        }

        internal static void WriteTailByteForMultipleGifs(GifToolMainForm mainForm, string[] filePaths)
        {
            ImageInputValidator.ValidateGifs(filePaths);
            int processedFiles = 0;
            int index = 0;

            mainForm.Enabled = false;
            try
            {
                mainForm.pBarTaskStatus.Visible = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                mainForm.pBarTaskStatus.Maximum = 100;

                foreach (string filePath in filePaths)
                {
                    index++;
                    try
                    {
                        // Update status with current file being processed
                        SetStatusText(mainForm, string.Format(
                            SteamGifCropper.Properties.Resources.Status_ModifyingTailBytesProgress,
                            index,
                            filePaths.Length,
                            Path.GetFileName(filePath)));
                            
                        if (ProcessTailByte(filePath))
                            processedFiles++;
                    }
                    catch (Exception ex)
                    {
                        WindowsThemeManager.ShowThemeAwareMessageBox(
                            mainForm,
                            string.Format(SteamGifCropper.Properties.Resources.Error_ProcessingFile,
                                          Path.GetFileName(filePath), ex.Message),
                            SteamGifCropper.Properties.Resources.Title_FileProcessingError,
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    SetProgressBar(mainForm.pBarTaskStatus, index, filePaths.Length);
                }

                WindowsThemeManager.ShowThemeAwareMessageBox(
                    mainForm,
                    string.Format(SteamGifCropper.Properties.Resources.Message_ProcessedFiles,
                                  processedFiles, filePaths.Length),
                    SteamGifCropper.Properties.Resources.Title_Success,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(mainForm, string.Format(SteamGifCropper.Properties.Resources.Error_Occurred, ex.Message),
                                SteamGifCropper.Properties.Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                mainForm.Enabled = true;
                SetProgressBar(mainForm.pBarTaskStatus, 0, mainForm.pBarTaskStatus.Maximum);
                //mainForm.pBarTaskStatus.Visible = false;
                SetStatusText(mainForm, SteamGifCropper.Properties.Resources.Status_Idle);
            }
        }

        internal static bool ProcessTailByte(string filePath) => ReplaceLastByte(filePath, GifTrailer, SteamTrailer);

        // -1 for an empty file.
        internal static int ReadLastByte(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length == 0) return -1;
            stream.Seek(-1, SeekOrigin.End);
            return stream.ReadByte();
        }

        // Changes only the last byte in place, and only if it equals `from`: rewriting the whole file could
        // destroy the user's source if the write were interrupted.
        private static bool ReplaceLastByte(string path, byte from, byte to)
        {
            if (ReadLastByte(path) != from) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
            stream.Seek(-1, SeekOrigin.End);
            stream.WriteByte(to);
            return true;
        }

    }
}

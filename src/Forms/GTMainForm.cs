using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using ImageMagick;

namespace GifProcessorApp
{
    public partial class GifToolMainForm : Form
    {
        public int DitherMethod { get; private set; } = 0;
        private bool _isDarkMode;
        private readonly bool _useFfmpegForResize;

        public GifToolMainForm()
        {
            try
            {
                InitializeComponent();
                _useFfmpegForResize = CheckFfmpegAvailable();
                UpdateUIText();

                // Initialize theme
                _isDarkMode = WindowsThemeManager.IsDarkModeEnabled();
                ApplyCurrentTheme();

                // Set initial state
                GifProcessor.SetStatusText(this, SteamGifCropper.Properties.Resources.Status_Ready);
                //pBarTaskStatus.Visible = false;
                label1.Text = SteamGifCropper.Properties.Resources.Label_GifsicleNotice;

                // Ensure proper form state
                this.WindowState = FormWindowState.Normal;
                this.StartPosition = FormStartPosition.CenterScreen;

                // Register for theme changes
                SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

                UpdateResourceLimitLabel();
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(SteamGifCropper.Properties.Resources.Error_InitializationFailed, ex.Message),
                                SteamGifCropper.Properties.Resources.Title_InitializationError,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);
                throw;
            }
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.VisualStyle)
            {
                // Check if theme changed
                bool newDarkMode = WindowsThemeManager.IsDarkModeEnabled();
                if (newDarkMode != _isDarkMode)
                {
                    _isDarkMode = newDarkMode;
                    this.BeginInvoke(new Action(ApplyCurrentTheme));
                }
            }
        }

        private void ApplyCurrentTheme()
        {
            try
            {
                WindowsThemeManager.ApplyThemeToControl(this, _isDarkMode);
                WindowsThemeManager.ApplyThemeToControl(conMenuLangSwitch, _isDarkMode);
                WindowsThemeManager.ApplyThemeToControl(btnResizeNfpsGIF, _isDarkMode);
                this.Refresh();
            }
            catch (Exception ex)
            {
                // Silently handle theme application errors
                System.Diagnostics.Debug.WriteLine($"Theme application error: {ex.Message}");
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
            base.OnHandleDestroyed(e);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Bounds = e.SuggestedRectangle;
            AutoScaleDimensions = new SizeF(e.DeviceDpiNew, e.DeviceDpiNew);
            PerformLayout();
        }

        private async Task ExecuteWithErrorHandling(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void ShowError(Exception ex)
        {
            WindowsThemeManager.ShowThemeAwareMessageBox(this,
                string.Format(SteamGifCropper.Properties.Resources.Error_Occurred, ex.Message),
                SteamGifCropper.Properties.Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static bool CheckFfmpegAvailable()
        {
            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "ffmpeg",
                        Arguments = "-version",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    }
                };
                process.Start();
                bool finished = process.WaitForExit(1000);
                if (!finished)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to kill FFmpeg check process: {ex.Message}");
                    }
                    return false;
                }
                return process.ExitCode == 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FFmpeg availability check failed: {ex.Message}");
                return false;
            }
        }

        private async void btnSplitGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() => GifProcessor.StartProcessing(this));
        }

        private async void btnResizeGif766_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() => GifProcessor.ResizeGifTo766(this));
        }

        private async void btnWriteTailByte_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() =>
            {
                GifProcessor.WriteTailByteForMultipleGifs(this);
                return Task.CompletedTask;
            });
        }

        private async void btnRestoreTailByte_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() =>
            {
                GifProcessor.RestoreTailByteForMultipleGifs(this);
                return Task.CompletedTask;
            });
        }

        private async void btnSplitGIFWithReducedPalette_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () =>
            {
                using (var dialog = new MergeFiveGifsDialog())
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        await GifProcessor.MergeAndSplitFiveGifs(
                            this,
                            dialog.SelectedFilePaths);
                    }
                }
            });
        }

        private async void btnMp4ToGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.ConvertMp4ToGif(this));
        }

        private async void btnMerge2to5GifToOne_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () =>
            {
                using (var dialog = new MergeGifsDialog())
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        await GifProcessor.MergeMultipleGifs(dialog.SelectedFilePaths, dialog.OutputFilePath, this);
                    }
                }
            });
        }

        private async void btnConcatenateGifs_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () =>
            {
                using (var dialog = new ConcatenateGifsDialog())
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        await GifProcessor.ConcatenateGifs(this, dialog.Settings);
                    }
                }
            });
        }

        private async void btnGridMosaic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.GridMosaic(this));
        }

        private async void btnSlotMachineStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.SlotMachineStaticImage(this));
        }

        private async void btnSlotMachineGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.SlotMachineGif(this));
        }

        private async void btnQuicksandStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.QuicksandStaticImage(this));
        }

        private async void btnQuicksandGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.QuicksandGif(this));
        }

        private async void btnRippleStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.RippleStaticImage(this));
        }

        private async void btnRippleGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.RippleGif(this));
        }

        private async void btnWindStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.WindStaticImage(this));
        }

        private async void btnWindGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.WindGif(this));
        }

        private async void btnRainStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.RainStaticImage(this));
        }

        private async void btnRainGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.RainGif(this));
        }

        private async void btnWaterStatic_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.WaterStaticImage(this));
        }

        private async void btnWaterGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.WaterGif(this));
        }

        private async void btnMorphTransition_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.MorphTransition(this));
        }

        private async void btnGifsicleSingle_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.OptimizeSingleGif(this));
        }

        private async void btnAutoFitSize_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.AutoFitGifsToSize(this));
        }

        private async void btnReverseGIF_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.ReverseGif(this));
        }

        private async void btnScrollStaticImage_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.ScrollStaticImage(this));
        }

        private async void btnScrollAnimatedGif_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(async () => await GifProcessor.ScrollAnimatedGif(this));
        }

        private async void btnOverlayGIF_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() => GifProcessor.OverlayGif(this));
        }

        private async void btnResizeNfpsGIF_Click(object sender, EventArgs e)
        {
            await ExecuteWithErrorHandling(() =>
            {
                using var dialog = new ResizeNfpsGifDialog();
                dialog.ShowDialog(this);
                return Task.CompletedTask;
            });
        }

        private void radioBtnDNone_Click(object sender, EventArgs e) => DitherMethod = 0;
        private void radioBtnDro64_Click(object sender, EventArgs e) => DitherMethod = 1;
        private void radioBtnDo8_Click(object sender, EventArgs e) => DitherMethod = 2;
        private void radioBtnDDefault_Click(object sender, EventArgs e) => DitherMethod = 3;

        /// <summary>
        /// Switch language for testing purposes
        /// </summary>
        /// <param name="culture">Culture code: "en", "zh-TW", or "ja"</param>
        public void SwitchLanguage(string culture)
        {
            try
            {
                Program.InitializeLocalization(culture);

                // Update the form text and controls
                UpdateUIText();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        /// <summary>
        /// Update all UI text elements with current culture
        /// </summary>
        private void UpdateUIText()
        {
            try
            {
                var resources = new ComponentResourceManager(typeof(GifToolMainForm));

                ApplyResourcesRecursively(this, resources);

                // Update context menu items if resource entries exist
                resources.ApplyResources(conMenuLangSwitch, conMenuLangSwitch.Name);
                ApplyToolStripItemsRecursively(conMenuLangSwitch.Items, resources);

                // Reassign control captions from resources so they update with the culture
                btnSplitGif.Text = SteamGifCropper.Properties.Resources.Button_SplitGif;
                btnResizeGif766.Text = SteamGifCropper.Properties.Resources.Button_ResizeGif;
                btnWriteTailByte.Text = SteamGifCropper.Properties.Resources.Button_WriteTailByte;
                btnRestoreTailByte.Text = SteamGifCropper.Properties.Resources.Button_RestoreTailByte;
                btnMergeAndSplit.Text = SteamGifCropper.Properties.Resources.Button_MergeAndSplit;
                btnMp4ToGif.Text = SteamGifCropper.Properties.Resources.Button_Mp4ToGif;
                radioBtnDDefault.Text = SteamGifCropper.Properties.Resources.Radio_Default;
                radioBtnDo8.Text = SteamGifCropper.Properties.Resources.Radio_o8;
                radioBtnDro64.Text = SteamGifCropper.Properties.Resources.Radio_ro64;
                radioBtnDNone.Text = SteamGifCropper.Properties.Resources.Radio_None;
                chkGifsicle.Text = SteamGifCropper.Properties.Resources.CheckBox_GifsicleOptimization;
                label2.Text = SteamGifCropper.Properties.Resources.Label_Lossy;
                label3.Text = SteamGifCropper.Properties.Resources.Label_Palette;
                label4.Text = SteamGifCropper.Properties.Resources.Label_Optimize;
                groupDither.Text = SteamGifCropper.Properties.Resources.Group_Dither;
                lblGifsicleMinKB.Text = SteamGifCropper.Properties.Resources.Label_GifsicleMinKB;
                lblGifsicleTimeout.Text = SteamGifCropper.Properties.Resources.Label_GifsicleTimeout;
                btnGifsicleSingle.Text = SteamGifCropper.Properties.Resources.Button_GifsicleSingle;
                chkAutoFitSplit.Text = SteamGifCropper.Properties.Resources.CheckBox_AutoFitSplit;
                lblAutoFitTries.Text = SteamGifCropper.Properties.Resources.Label_AutoFitTries;
                btnAutoFitSize.Text = SteamGifCropper.Properties.Resources.Button_AutoFitSize;
                btnMerge2to5GifToOne.Text = SteamGifCropper.Properties.Resources.Button_MergeGifs;
                btnReverseGIF.Text = SteamGifCropper.Properties.Resources.Button_ReverseGif;
                btnScrollStaticImage.Text = SteamGifCropper.Properties.Resources.Button_ScrollStaticImage;
                btnOverlayGIF.Text = SteamGifCropper.Properties.Resources.Button_OverlayGif;
                btnResizeNfpsGIF.Text = SteamGifCropper.Properties.Resources.Button_ResizeNfpsGif;
                if (_useFfmpegForResize)
                {
                    btnResizeNfpsGIF.Text = "FFMPEG: " + btnResizeNfpsGIF.Text;
                }
                btnConcatenateGifs.Text = SteamGifCropper.Properties.Resources.GTMainForm_ConcatenateGifs;
                btnGridMosaic.Text = SteamGifCropper.Properties.Resources.Button_GridMosaic;
                btnSlotMachineStatic.Text = SteamGifCropper.Properties.Resources.Button_SlotMachineStatic;
                btnSlotMachineGif.Text = SteamGifCropper.Properties.Resources.Button_SlotMachineGif;
                btnQuicksandStatic.Text = SteamGifCropper.Properties.Resources.Button_QuicksandStatic;
                btnQuicksandGif.Text = SteamGifCropper.Properties.Resources.Button_QuicksandGif;
                btnRippleStatic.Text = SteamGifCropper.Properties.Resources.Button_RippleStatic;
                btnRippleGif.Text = SteamGifCropper.Properties.Resources.Button_RippleGif;
                btnWindStatic.Text = SteamGifCropper.Properties.Resources.Button_WindStatic;
                btnWindGif.Text = SteamGifCropper.Properties.Resources.Button_WindGif;
                btnRainStatic.Text = SteamGifCropper.Properties.Resources.Button_RainStatic;
                btnRainGif.Text = SteamGifCropper.Properties.Resources.Button_RainGif;
                btnWaterStatic.Text = SteamGifCropper.Properties.Resources.Button_WaterStatic;
                btnWaterGif.Text = SteamGifCropper.Properties.Resources.Button_WaterGif;
                btnMorphTransition.Text = SteamGifCropper.Properties.Resources.Button_MorphTransition;
                btnScrollAnimatedGif.Text = SteamGifCropper.Properties.Resources.Button_ScrollAnimatedGif;
                label1.Text = SteamGifCropper.Properties.Resources.Label_GifsicleNotice;
                lblFramerate.Text = SteamGifCropper.Properties.Resources.Label_Framerate;
                lblFPS.Text = SteamGifCropper.Properties.Resources.Label_FPS;

                this.Text = "Steam GIF Cropper"; // Keep main title in English

                // A status left over from startup or a finished operation follows the language too.
                if (lblStatus.Text is "Ready" or "就緒" or "準備完了")
                {
                    GifProcessor.SetStatusText(this, SteamGifCropper.Properties.Resources.Status_Ready);
                }
                else if (lblStatus.Text is "Idle." or "閒置" or "待機中")
                {
                    GifProcessor.SetStatusText(this, SteamGifCropper.Properties.Resources.Status_Idle);
                }

                UpdateResourceLimitLabel();
                DialogLayout.FitContainer(panelGifsicle);

                this.Invalidate(true);
                this.Update();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to update UI text: {ex.Message}");
            }
        }

        private void UpdateResourceLimitLabel()
        {
            try
            {
                ulong memMb = ResourceLimits.Memory / (1024UL * 1024UL);
                ulong diskMb = ResourceLimits.Disk / (1024UL * 1024UL);
                lblResourceLimitDesc.Text = string.Format(SteamGifCropper.Properties.Resources.Label_ResourceLimitDesc, memMb, diskMb);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to update resource limit label: {ex.Message}");
            }
        }

        private void ApplyResourcesRecursively(Control control, ComponentResourceManager resources)
        {
            resources.ApplyResources(control, control.Name);
            foreach (Control child in control.Controls)
            {
                ApplyResourcesRecursively(child, resources);
            }
        }

        private void ApplyToolStripItemsRecursively(ToolStripItemCollection items, ComponentResourceManager resources)
        {
            foreach (ToolStripItem item in items)
            {
                resources.ApplyResources(item, item.Name);
                if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
                {
                    ApplyToolStripItemsRecursively(dropDownItem.DropDownItems, resources);
                }
            }
        }

        private void btnLanguageChange_Click(object sender, EventArgs e)
        {
            conMenuLangSwitch.Show(btnLanguageChange, new Point(0, btnLanguageChange.Height));
        }

        private void toolStripLangEnglish_Click(object sender, EventArgs e)
        {
            SwitchLanguage("en");
            conMenuLangSwitch.Close();
        }

        private void toolStripLangTradChinese_Click(object sender, EventArgs e)
        {
            SwitchLanguage("zh-TW");
            conMenuLangSwitch.Close();
        }

        private void toolStripLangJapanese_Click(object sender, EventArgs e)
        {
            SwitchLanguage("ja");
            conMenuLangSwitch.Close();
        }
    }
}

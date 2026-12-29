using System;
using System.IO;
using System.Resources;
using System.Threading;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public partial class ResizeNfpsGifDialog : Form
    {
        public string InputGifPath => txtGifPath.Text;
        public int NewWidth => (int)numWidth.Value;
        public int NewHeight => (int)numHeight.Value;
        public int NewFps => (int)numFps.Value;

        private double _aspectRatio = 1.0;
        private bool _suppressEvents;
        private CancellationTokenSource _running; // set while a conversion is in progress
        private readonly ResourceManager _resources = new("SteamGifCropper.Resources.ResizeNfpsGifDialog", typeof(ResizeNfpsGifDialog).Assembly);

        public ResizeNfpsGifDialog()
        {
            InitializeComponent();
            UpdateUIText();
            DialogLayout.FitLabels(this);
        }

        // Closing (or Cancel) during a conversion cancels it; the dialog can be closed once it has stopped.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running != null)
            {
                _running.Cancel();
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            WindowsThemeManager.ApplyThemeToControl(this, WindowsThemeManager.IsDarkModeEnabled());
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);

            if (value && IsHandleCreated)
            {
                WindowsThemeManager.SetDarkModeForWindow(this.Handle, WindowsThemeManager.IsDarkModeEnabled());
            }
        }

        /// <summary>
        /// Refreshes user interface text based on the current culture.
        /// </summary>
        public void UpdateUIText()
        {
            lblGif.Text = _resources.GetString("lblGif.Text") ?? lblGif.Text;
            btnBrowse.Text = _resources.GetString("btnBrowse.Text") ?? btnBrowse.Text;
            lblOriginalLabel.Text = _resources.GetString("lblOriginalLabel.Text") ?? lblOriginalLabel.Text;
            lblWidth.Text = _resources.GetString("lblWidth.Text") ?? lblWidth.Text;
            lblHeight.Text = _resources.GetString("lblHeight.Text") ?? lblHeight.Text;
            lblFps.Text = _resources.GetString("lblFps.Text") ?? lblFps.Text;
            chkLockRatio.Text = _resources.GetString("chkLockRatio.Text") ?? chkLockRatio.Text;
            btnOk.Text = _resources.GetString("btnOk.Text") ?? btnOk.Text;
            btnCancel.Text = _resources.GetString("btnCancel.Text") ?? btnCancel.Text;
            Text = _resources.GetString("$this.Text") ?? Text;
        }

        private void BtnBrowse_Click(object sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.FileDialog_SelectGifResize
            };
            if (dialog.ShowDialog() == DialogResult.OK)
            {
                LoadGif(dialog.FileName);
            }
        }

        internal void LoadGif(string path)
        {
            try
            {
                var info = GifInfo.Read(path);
                txtGifPath.Text = path;
                lblOriginal.Text = $"{info.Size.Width}×{info.Size.Height}, {info.Fps:0.##} fps";
                _aspectRatio = (double)info.Size.Width / info.Size.Height;
                SetValues((numWidth, info.Size.Width), (numHeight, info.Size.Height), (numFps, Math.Round((decimal)info.Fps)));
            }
            catch (Exception ex)
            {
                // Don't leave a file selected whose size and speed fields belong to another one.
                txtGifPath.Text = string.Empty;
                lblOriginal.Text = string.Empty;
                ShowMessage(string.Format(SteamGifCropper.Properties.Resources.Error_Occurred, ex.Message),
                    SteamGifCropper.Properties.Resources.Title_Error, MessageBoxIcon.Error);
            }
        }

        // Sets inputs without triggering the aspect-ratio lock, limited to what each one accepts.
        private void SetValues(params (NumericUpDown Input, decimal Value)[] values)
        {
            _suppressEvents = true;
            try
            {
                foreach (var (input, value) in values)
                {
                    input.Value = Math.Clamp(Math.Round(value), input.Minimum, input.Maximum);
                }
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void NumWidth_ValueChanged(object sender, EventArgs e)
        {
            if (_suppressEvents || !chkLockRatio.Checked) return;
            SetValues((numHeight, numWidth.Value / (decimal)_aspectRatio));
        }

        private void NumHeight_ValueChanged(object sender, EventArgs e)
        {
            if (_suppressEvents || !chkLockRatio.Checked) return;
            SetValues((numWidth, numHeight.Value * (decimal)_aspectRatio));
        }

        private void ChkLockRatio_CheckedChanged(object sender, EventArgs e)
        {
            if (chkLockRatio.Checked)
            {
                _aspectRatio = numHeight.Value > 0 ? (double)numWidth.Value / (double)numHeight.Value : 1.0;
            }
        }

        private async void BtnOk_Click(object sender, EventArgs e)
        {
            if (!File.Exists(InputGifPath))
            {
                ShowMessage(SteamGifCropper.Properties.Resources.Error_SelectGif,
                    SteamGifCropper.Properties.Resources.Title_Error, MessageBoxIcon.Error);
                return;
            }

            using var saveDialog = new SaveFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.FileDialog_GifFilter,
                FileName = Path.GetFileNameWithoutExtension(InputGifPath) + "_resized.gif"
            };
            if (saveDialog.ShowDialog() != DialogResult.OK) return;

            using var cancellation = new CancellationTokenSource();
            _running = cancellation;
            SetInputsEnabled(false);
            string message, title;
            MessageBoxIcon icon;
            try
            {
                await GifProcessor.ResizeAndRefps(Owner as GifToolMainForm, InputGifPath, saveDialog.FileName,
                    NewWidth, NewHeight, NewFps, cancellation.Token);
                message = string.Format(SteamGifCropper.Properties.Resources.Message_ResizeComplete, saveDialog.FileName);
                title = SteamGifCropper.Properties.Resources.Title_Success;
                icon = MessageBoxIcon.Information;
            }
            catch (Exception ex)
            {
                if (cancellation.IsCancellationRequested) return;
                message = string.Format(SteamGifCropper.Properties.Resources.Error_ResizeFailed, ex.Message);
                title = SteamGifCropper.Properties.Resources.Title_Error;
                icon = MessageBoxIcon.Error;
            }
            finally
            {
                _running = null;
                SetInputsEnabled(true);
            }
            ShowMessage(message, title, icon);
        }

        private void SetInputsEnabled(bool enabled)
        {
            foreach (Control control in Controls)
            {
                if (control != btnCancel) control.Enabled = enabled;
            }
        }

        private void ShowMessage(string text, string title, MessageBoxIcon icon) =>
            WindowsThemeManager.ShowThemeAwareMessageBox(this, text, title, MessageBoxButtons.OK, icon);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace GifProcessorApp
{
    public partial class MergeGifsDialog : Form
    {
        public List<string> SelectedFilePaths { get; private set; }
        public string OutputFilePath { get; private set; }

        private ListBox lstGifFiles;
        private Button btnAddFiles;
        private Button btnRemoveSelected;
        private Button btnMoveUp;
        private Button btnMoveDown;
        private TextBox txtOutputPath;
        private Button btnBrowseOutput;
        private Button btnOK;
        private Button btnCancel;
        private Label lblGifFiles;
        private Label lblOutput;
        private Label lblInstructions;
        private string _suggestedOutput = string.Empty;

        public MergeGifsDialog()
        {
            SelectedFilePaths = new List<string>();
            InitializeComponent();
            DialogLayout.FitLabels(this);
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            bool isDarkMode = WindowsThemeManager.IsDarkModeEnabled();
            
            if (isDarkMode)
            {
                BackColor = System.Drawing.Color.FromArgb(32, 32, 32);
                ForeColor = System.Drawing.Color.White;
                ApplyDarkThemeToControls(this.Controls);
            }
            else
            {
                BackColor = System.Drawing.SystemColors.Control;
                ForeColor = System.Drawing.SystemColors.ControlText;
                ApplyLightThemeToControls(this.Controls);
            }
            
            if (IsHandleCreated)
            {
                WindowsThemeManager.SetDarkModeForWindow(this.Handle, isDarkMode);
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            
            if (value && IsHandleCreated)
            {
                bool isDarkMode = WindowsThemeManager.IsDarkModeEnabled();
                WindowsThemeManager.SetDarkModeForWindow(this.Handle, isDarkMode);
            }
        }

        private void ApplyDarkThemeToControls(Control.ControlCollection controls)
        {
            foreach (Control control in controls)
            {
                if (control is Label label)
                {
                    label.BackColor = System.Drawing.Color.Transparent;
                    label.ForeColor = System.Drawing.Color.White;
                }
                else if (control is TextBox textBox)
                {
                    textBox.BackColor = System.Drawing.Color.FromArgb(64, 64, 64);
                    textBox.ForeColor = System.Drawing.Color.White;
                }
                else if (control is Button button)
                {
                    button.BackColor = System.Drawing.Color.FromArgb(64, 64, 64);
                    button.ForeColor = System.Drawing.Color.White;
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderColor = System.Drawing.Color.FromArgb(128, 128, 128);
                }
                else if (control is ListBox listBox)
                {
                    listBox.BackColor = System.Drawing.Color.FromArgb(64, 64, 64);
                    listBox.ForeColor = System.Drawing.Color.White;
                }
                else if (control is ComboBox comboBox)
                {
                    comboBox.BackColor = System.Drawing.Color.FromArgb(64, 64, 64);
                    comboBox.ForeColor = System.Drawing.Color.White;
                }
                
                if (control.HasChildren)
                {
                    ApplyDarkThemeToControls(control.Controls);
                }
            }
        }

        private void ApplyLightThemeToControls(Control.ControlCollection controls)
        {
            foreach (Control control in controls)
            {
                if (control is Label label)
                {
                    label.BackColor = System.Drawing.Color.Transparent;
                    label.ForeColor = System.Drawing.SystemColors.ControlText;
                }
                else if (control is TextBox textBox)
                {
                    textBox.BackColor = System.Drawing.SystemColors.Window;
                    textBox.ForeColor = System.Drawing.SystemColors.WindowText;
                }
                else if (control is Button button)
                {
                    button.BackColor = System.Drawing.SystemColors.Control;
                    button.ForeColor = System.Drawing.SystemColors.ControlText;
                    button.FlatStyle = FlatStyle.Standard;
                    button.UseVisualStyleBackColor = true;
                }
                else if (control is ListBox listBox)
                {
                    listBox.BackColor = System.Drawing.SystemColors.Window;
                    listBox.ForeColor = System.Drawing.SystemColors.WindowText;
                }
                else if (control is ComboBox comboBox)
                {
                    comboBox.BackColor = System.Drawing.SystemColors.Window;
                    comboBox.ForeColor = System.Drawing.SystemColors.WindowText;
                }
                
                if (control.HasChildren)
                {
                    ApplyLightThemeToControls(control.Controls);
                }
            }
        }

        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(MergeGifsDialog));
            lblInstructions = new Label();
            lblGifFiles = new Label();
            lstGifFiles = new ListBox();
            btnAddFiles = new Button();
            btnRemoveSelected = new Button();
            btnMoveUp = new Button();
            btnMoveDown = new Button();
            lblOutput = new Label();
            txtOutputPath = new TextBox();
            btnBrowseOutput = new Button();
            btnOK = new Button();
            btnCancel = new Button();
            SuspendLayout();
            // 
            // lblInstructions
            // 
            lblInstructions.Location = new System.Drawing.Point(14, 9);
            lblInstructions.Margin = new Padding(41, 0, 41, 0);
            lblInstructions.Name = "lblInstructions";
            lblInstructions.Size = new System.Drawing.Size(371, 22);
            lblInstructions.TabIndex = 0;
            lblInstructions.Text = SteamGifCropper.Properties.Resources.MergeDialog_Instructions;
            // 
            // lblGifFiles
            // 
            lblGifFiles.Location = new System.Drawing.Point(14, 42);
            lblGifFiles.Margin = new Padding(41, 0, 41, 0);
            lblGifFiles.Name = "lblGifFiles";
            lblGifFiles.Size = new System.Drawing.Size(108, 20);
            lblGifFiles.TabIndex = 1;
            lblGifFiles.Text = SteamGifCropper.Properties.Resources.MergeDialog_GifFiles;
            // 
            // lstGifFiles
            // 
            lstGifFiles.ItemHeight = 15;
            lstGifFiles.Location = new System.Drawing.Point(14, 61);
            lstGifFiles.Margin = new Padding(41, 19, 41, 19);
            lstGifFiles.Name = "lstGifFiles";
            lstGifFiles.Size = new System.Drawing.Size(420, 169);
            lstGifFiles.TabIndex = 2;
            // 
            // btnAddFiles
            // 
            btnAddFiles.Location = new System.Drawing.Point(440, 61);
            btnAddFiles.Margin = new Padding(41, 19, 41, 19);
            btnAddFiles.Name = "btnAddFiles";
            btnAddFiles.Size = new System.Drawing.Size(101, 28);
            btnAddFiles.TabIndex = 3;
            btnAddFiles.Text = SteamGifCropper.Properties.Resources.MergeDialog_AddFiles;
            btnAddFiles.UseVisualStyleBackColor = true;
            btnAddFiles.Click += BtnAddFiles_Click;
            // 
            // btnRemoveSelected
            // 
            btnRemoveSelected.Location = new System.Drawing.Point(440, 95);
            btnRemoveSelected.Margin = new Padding(41, 19, 41, 19);
            btnRemoveSelected.Name = "btnRemoveSelected";
            btnRemoveSelected.Size = new System.Drawing.Size(101, 25);
            btnRemoveSelected.TabIndex = 4;
            btnRemoveSelected.Text = SteamGifCropper.Properties.Resources.MergeDialog_Remove;
            btnRemoveSelected.UseVisualStyleBackColor = true;
            btnRemoveSelected.Click += BtnRemoveSelected_Click;
            // 
            // btnMoveUp
            // 
            btnMoveUp.Location = new System.Drawing.Point(440, 126);
            btnMoveUp.Margin = new Padding(41, 19, 41, 19);
            btnMoveUp.Name = "btnMoveUp";
            btnMoveUp.Size = new System.Drawing.Size(101, 25);
            btnMoveUp.TabIndex = 5;
            btnMoveUp.Text = SteamGifCropper.Properties.Resources.MergeDialog_MoveUp;
            btnMoveUp.UseVisualStyleBackColor = true;
            btnMoveUp.Click += BtnMoveUp_Click;
            // 
            // btnMoveDown
            // 
            btnMoveDown.Location = new System.Drawing.Point(440, 157);
            btnMoveDown.Margin = new Padding(41, 19, 41, 19);
            btnMoveDown.Name = "btnMoveDown";
            btnMoveDown.Size = new System.Drawing.Size(101, 25);
            btnMoveDown.TabIndex = 6;
            btnMoveDown.Text = SteamGifCropper.Properties.Resources.MergeDialog_MoveDown;
            btnMoveDown.UseVisualStyleBackColor = true;
            btnMoveDown.Click += BtnMoveDown_Click;
            // 
            // lblOutput
            // 
            lblOutput.Location = new System.Drawing.Point(14, 245);
            lblOutput.Margin = new Padding(41, 0, 41, 0);
            lblOutput.Name = "lblOutput";
            lblOutput.Size = new System.Drawing.Size(133, 20);
            lblOutput.TabIndex = 8;
            lblOutput.Text = SteamGifCropper.Properties.Resources.MergeDialog_OutputFile;
            //
            // txtOutputPath
            //
            txtOutputPath.Location = new System.Drawing.Point(14, 263);
            txtOutputPath.Margin = new Padding(41, 19, 41, 19);
            txtOutputPath.Name = "txtOutputPath";
            txtOutputPath.ReadOnly = true;
            txtOutputPath.Size = new System.Drawing.Size(420, 23);
            txtOutputPath.TabIndex = 9;
            //
            // btnBrowseOutput
            //
            btnBrowseOutput.Location = new System.Drawing.Point(440, 260);
            btnBrowseOutput.Margin = new Padding(41, 19, 41, 19);
            btnBrowseOutput.Name = "btnBrowseOutput";
            btnBrowseOutput.Size = new System.Drawing.Size(101, 26);
            btnBrowseOutput.TabIndex = 10;
            btnBrowseOutput.Text = SteamGifCropper.Properties.Resources.Button_Browse;
            btnBrowseOutput.UseVisualStyleBackColor = true;
            btnBrowseOutput.Click += BtnBrowseOutput_Click;
            // 
            // btnOK
            // 
            btnOK.Location = new System.Drawing.Point(334, 299);
            btnOK.Margin = new Padding(41, 19, 41, 19);
            btnOK.Name = "btnOK";
            btnOK.Size = new System.Drawing.Size(100, 25);
            btnOK.TabIndex = 11;
            btnOK.Text = SteamGifCropper.Properties.Resources.MergeDialog_Merge;
            btnOK.UseVisualStyleBackColor = true;
            btnOK.Click += BtnOK_Click;
            //
            // btnCancel
            //
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new System.Drawing.Point(440, 299);
            btnCancel.Margin = new Padding(41, 19, 41, 19);
            btnCancel.Name = "btnCancel";
            btnCancel.Size = new System.Drawing.Size(100, 25);
            btnCancel.TabIndex = 12;
            btnCancel.Text = SteamGifCropper.Properties.Resources.MergeDialog_Cancel;
            btnCancel.UseVisualStyleBackColor = true;
            //
            // MergeGifsDialog
            //
            AcceptButton = btnOK;
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            CancelButton = btnCancel;
            ClientSize = new System.Drawing.Size(556, 331);
            Controls.Add(lstGifFiles);
            Controls.Add(lblInstructions);
            Controls.Add(lblGifFiles);
            Controls.Add(btnAddFiles);
            Controls.Add(btnRemoveSelected);
            Controls.Add(btnMoveUp);
            Controls.Add(btnMoveDown);
            Controls.Add(txtOutputPath);
            Controls.Add(btnBrowseOutput);
            Controls.Add(btnOK);
            Controls.Add(btnCancel);
            Controls.Add(lblOutput);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            Icon = (System.Drawing.Icon)resources.GetObject("$this.Icon");
            Margin = new Padding(41, 19, 41, 19);
            MaximizeBox = false;
            MinimizeBox = false;
            Name = "MergeGifsDialog";
            StartPosition = FormStartPosition.CenterParent;
            Text = SteamGifCropper.Properties.Resources.MergeDialog_Title;
            ResumeLayout(false);
            PerformLayout();
        }

        private void BtnAddFiles_Click(object sender, EventArgs e)
        {
            if (lstGifFiles.Items.Count >= 5)
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(this, SteamGifCropper.Properties.Resources.Message_GifFileCount, 
                               SteamGifCropper.Properties.Resources.Title_Warning, 
                               MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var openFileDialog = new OpenFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.MergeDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.MergeDialog_SelectGifFiles,
                Multiselect = true
            })
            {
                if (openFileDialog.ShowDialog() == DialogResult.OK)
                {
                    foreach (string fileName in openFileDialog.FileNames)
                    {
                        if (lstGifFiles.Items.Count >= 5) break;
                        
                        if (!lstGifFiles.Items.Cast<string>().Contains(fileName))
                        {
                            lstGifFiles.Items.Add(fileName);
                        }
                    }
                    
                    UpdateOutputPath();
                }
            }
        }

        private void BtnRemoveSelected_Click(object sender, EventArgs e)
        {
            if (lstGifFiles.SelectedIndex >= 0)
            {
                lstGifFiles.Items.RemoveAt(lstGifFiles.SelectedIndex);
                UpdateOutputPath();
            }
        }

        private void BtnMoveUp_Click(object sender, EventArgs e)
        {
            int selectedIndex = lstGifFiles.SelectedIndex;
            if (selectedIndex > 0)
            {
                var item = lstGifFiles.Items[selectedIndex];
                lstGifFiles.Items.RemoveAt(selectedIndex);
                lstGifFiles.Items.Insert(selectedIndex - 1, item);
                lstGifFiles.SelectedIndex = selectedIndex - 1;
            }
        }

        private void BtnMoveDown_Click(object sender, EventArgs e)
        {
            int selectedIndex = lstGifFiles.SelectedIndex;
            if (selectedIndex >= 0 && selectedIndex < lstGifFiles.Items.Count - 1)
            {
                var item = lstGifFiles.Items[selectedIndex];
                lstGifFiles.Items.RemoveAt(selectedIndex);
                lstGifFiles.Items.Insert(selectedIndex + 1, item);
                lstGifFiles.SelectedIndex = selectedIndex + 1;
            }
        }

        private void BtnBrowseOutput_Click(object sender, EventArgs e)
        {
            using (var saveFileDialog = new SaveFileDialog
            {
                Filter = SteamGifCropper.Properties.Resources.MergeDialog_GifFilter,
                Title = SteamGifCropper.Properties.Resources.MergeDialog_SaveMergedGif,
                FileName = txtOutputPath.Text
            })
            {
                if (saveFileDialog.ShowDialog() == DialogResult.OK)
                {
                    DialogHelpers.SetConfirmedOutput(txtOutputPath, saveFileDialog.FileName);
                }
            }
        }

        private void UpdateOutputPath()
        {
            // The suggestion follows the first file until the user picks a path of their own.
            if (lstGifFiles.Items.Count > 0 && txtOutputPath.Text == _suggestedOutput)
            {
                string firstFile = lstGifFiles.Items[0].ToString();
                string directory = Path.GetDirectoryName(firstFile);
                string baseName = Path.GetFileNameWithoutExtension(firstFile);
                _suggestedOutput = Path.Combine(directory, $"{baseName}_merged.gif");
                txtOutputPath.Text = _suggestedOutput;
            }
        }

        private void BtnOK_Click(object sender, EventArgs e)
        {
            if (lstGifFiles.Items.Count < 2 || lstGifFiles.Items.Count > 5)
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(this, SteamGifCropper.Properties.Resources.Message_GifFileCount, 
                               SteamGifCropper.Properties.Resources.Title_Warning, 
                               MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            foreach (string filePath in lstGifFiles.Items.Cast<string>())
            {
                if (!File.Exists(filePath))
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(this,
                        string.Format(SteamGifCropper.Properties.Resources.MergeDialog_FileNotFound,
                                      Path.GetFileName(filePath)),
                        SteamGifCropper.Properties.Resources.Title_Error,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            if (string.IsNullOrEmpty(txtOutputPath.Text))
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(this,
                    SteamGifCropper.Properties.Resources.MergeDialog_RequireOutput,
                    SteamGifCropper.Properties.Resources.Title_Warning,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!DialogHelpers.ConfirmOutput(this, txtOutputPath, lstGifFiles.Items.Cast<string>().ToArray())) return;

            var outputDir = Path.GetDirectoryName(txtOutputPath.Text);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            {
                try
                {
                    Directory.CreateDirectory(outputDir);
                }
                catch (Exception ex)
                {
                    WindowsThemeManager.ShowThemeAwareMessageBox(this,
                        $"{SteamGifCropper.Properties.Resources.MergeDialog_CannotCreateDir}\n{ex.Message}",
                        SteamGifCropper.Properties.Resources.Title_Error,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            SelectedFilePaths = lstGifFiles.Items.Cast<string>().ToList();
            OutputFilePath = Path.GetFullPath(txtOutputPath.Text);

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
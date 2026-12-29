#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ImageMagick;
using SteamGifCropper.Properties;

namespace GifProcessorApp
{
    // Input/output checks shared by the operation dialogs.
    internal static class DialogHelpers
    {
        // Shows a path the user picked in a SaveFileDialog, which has already asked about overwriting.
        // The path is remembered in Tag, so the approval lapses as soon as the text differs from it.
        public static void SetConfirmedOutput(TextBox output, string path)
        {
            output.Text = path;
            output.Tag = path;
        }

        // Call from the OK handler. Refuses an output that would replace one of its own inputs, and asks
        // before overwriting a file the user has not already agreed to overwrite.
        public static bool ConfirmOutput(Form owner, TextBox output, params string[] inputs)
        {
            string outputPath = Path.GetFullPath(output.Text);
            if (inputs.Any(input => string.Equals(Path.GetFullPath(input), outputPath, StringComparison.OrdinalIgnoreCase)))
            {
                WindowsThemeManager.ShowThemeAwareMessageBox(owner, Resources.Dialog_OutputIsInput,
                    Resources.Title_Error, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (!File.Exists(outputPath) || Equals(output.Tag, output.Text)) return true;

            return WindowsThemeManager.ShowThemeAwareMessageBox(owner,
                string.Format(Resources.Dialog_ConfirmOverwrite, outputPath),
                Resources.Title_Warning, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        // The first frame as the engine will see it (on its full canvas, upright), without decoding the rest.
        public static MagickImage LoadFirstFrame(string path)
        {
            using var frame = new MagickImage(path);
            if (frame.ColorSpace == ColorSpace.CMYK) frame.ColorSpace = ColorSpace.sRGB;
            frame.AutoOrient();
            Size size = GifInfo.CanvasSize(frame);
            var canvas = new MagickImage(MagickColors.Transparent, (uint)size.Width, (uint)size.Height);
            canvas.Composite(frame, frame.Page.X, frame.Page.Y, CompositeOperator.Over);
            return canvas;
        }
    }
}

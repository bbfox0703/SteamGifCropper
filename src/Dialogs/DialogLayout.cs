#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace GifProcessorApp
{
    // The dialogs are laid out by hand for one language, but translated labels (and the system font)
    // differ in width. FitLabels makes every caption as wide as its text and moves whatever it would
    // cover to the right, then widens the form to match.
    internal static class DialogLayout
    {
        private const int Gap = 2;
        private const int MinMargin = 6;

        // Controls that share an area but are never shown together go in separate exclusiveGroups.
        public static void FitLabels(Form form, params IReadOnlyCollection<Control>[] exclusiveGroups)
        {
            int oldWidth = form.ClientSize.Width;

            // Long fields and the button column stay tied to the right-hand edge.
            var longFields = new List<(Control Control, int Margin)>();
            var rightButtons = new List<(Control Control, int Margin)>();
            foreach (Control control in form.Controls)
            {
                var entry = (control, oldWidth - control.Right);
                if (control is Button && control.Right > oldWidth * 0.75) rightButtons.Add(entry);
                else if (control is TextBox or ListBox or GroupBox && control.Width > oldWidth / 2) longFields.Add(entry);
            }

            int width = FitContainer(form, exclusiveGroups);
            if (width <= oldWidth) return;

            foreach (var (control, margin) in longFields) control.Width = width - margin - control.Left;
            foreach (var (control, margin) in rightButtons) control.Left = width - margin - control.Width;
            form.ClientSize = new Size(width, form.ClientSize.Height);
        }

        // Returns the client width the container needs. Controls only ever move right, so this can be
        // repeated after a language change.
        internal static int FitContainer(Control container, params IReadOnlyCollection<Control>[] exclusiveGroups)
        {
            var controls = container.Controls.Cast<Control>().ToList();
            int width = container.ClientSize.Width;
            int margin = Math.Max(MinMargin, width - controls.Where(c => !IsCaption(c)).Select(c => c.Right).DefaultIfEmpty(width).Max());

            foreach (Control control in controls)
            {
                if (control is GroupBox)
                {
                    control.Width += FitContainer(control) - control.ClientSize.Width;
                }
                else if (IsSingleLineCaption(control))
                {
                    control.AutoSize = true;
                    control.Size = control.PreferredSize;
                }
            }

            // A caption above its field that is taller than the gap goes up, not to the side.
            foreach (Control caption in controls.Where(IsSingleLineCaption))
            {
                foreach (Control field in controls)
                {
                    if (!IsCaption(field) && field.Left == caption.Left && field.Top > caption.Top && field.Top < caption.Bottom)
                    {
                        caption.Top = field.Top - caption.Height;
                    }
                }
            }

            var shared = controls.Except(exclusiveGroups.SelectMany(g => g)).ToList();
            var visibleTogether = exclusiveGroups.Length == 0
                ? new List<List<Control>> { shared }
                : exclusiveGroups.Select(g => shared.Concat(g).ToList()).ToList();

            // A group can push shared controls, which other groups then have to respect.
            bool moved;
            do
            {
                moved = false;
                foreach (var set in visibleTogether) moved |= PushApart(set);
            } while (moved);

            return Math.Max(width, controls.Max(c => c.Right + (IsCaption(c) ? MinMargin : margin)));
        }

        private static bool IsCaption(Control control) => control is Label or CheckBox or RadioButton;

        private static bool IsSingleLineCaption(Control control) =>
            IsCaption(control) && control.Text.Length > 0 && control.Height < control.Font.Height * 2;

        // Captions (or inputs) with the same left edge form a column and move together, so they stay aligned.
        private static bool PushApart(List<Control> controls)
        {
            bool moved = false;
            var placed = new List<Control>();
            foreach (var column in controls.GroupBy(c => (c.Left, Caption: IsCaption(c), Button: c is Button)).OrderBy(g => g.Key.Left).ToList())
            {
                int left = column.Key.Left;
                foreach (Control control in column)
                {
                    foreach (Control other in placed)
                    {
                        if (other.Right > control.Left && other.Top < control.Bottom && control.Top < other.Bottom)
                        {
                            left = Math.Max(left, other.Right + Gap);
                        }
                    }
                }
                if (left > column.Key.Left)
                {
                    foreach (Control control in column) control.Left = left;
                    moved = true;
                }
                placed.AddRange(column);
            }
            return moved;
        }
    }
}

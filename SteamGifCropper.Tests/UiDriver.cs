using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

/// <summary>Operates the real forms (shown off-screen) through their controls.</summary>
internal static class UiDriver
{
    public static void RunSync(Action<UiTestHost.Session> body) => UiTestHost.Run(ui =>
    {
        body(ui);
        return Task.CompletedTask;
    });

    public static T Show<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        return form;
    }

    private static FieldInfo Field(object owner, string field) =>
        owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingFieldException(owner.GetType().Name, field);

    public static T Get<T>(object owner, string field) => (T)Field(owner, field).GetValue(owner)!;

    public static void Click(Form form, string button) => Get<Button>(form, button).PerformClick();

    /// <summary>
    /// Fills in controls by field name: a number, a check mark, a text, or (by its English caption) a
    /// combo box choice. A Color is written to the field itself, since its picker is a system dialog.
    /// </summary>
    public static void Set(Form form, params (string Field, object Value)[] inputs)
    {
        foreach (var (field, value) in inputs)
        {
            switch (Get<object>(form, field))
            {
                case NumericUpDown number: number.Value = Convert.ToDecimal(value); break;
                case CheckBox check: check.Checked = (bool)value; break;
                case RadioButton radio: radio.Checked = (bool)value; break;
                case ComboBox combo: Choose(combo, (string)value); break;
                case TextBox text: text.Text = (string)value; break;
                case Color: Field(form, field).SetValue(form, value); break;
                default: throw new NotSupportedException(field);
            }
        }
    }

    public static string[] Choices(ComboBox combo) => combo.Items.Cast<object>().Select(i => combo.GetItemText(i)!).ToArray();

    public static void Choose(ComboBox combo, string caption)
    {
        int index = Array.IndexOf(Choices(combo), caption);
        Assert.True(index >= 0, $"no choice '{caption}' in {string.Join(", ", Choices(combo))}");
        combo.SelectedIndex = index;
    }

    /// <summary>
    /// Clicks a main form button that opens a modal dialog, and runs <paramref name="act"/> on that
    /// dialog. Whatever happens, the dialog is closed afterwards.
    /// </summary>
    public static void ClickAndUse(Form main, string button, Action<Form> act)
    {
        Exception? failure = null;
        bool used = false;
        ClickAndMeanwhile(main, button, () =>
        {
            var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f != main && f.Visible);
            if (dialog == null) return false;
            used = true;
            try { act(dialog); }
            catch (Exception ex) { failure = ex; }
            if (dialog.DialogResult == DialogResult.None) dialog.DialogResult = DialogResult.Cancel;
            return true;
        });
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        Assert.True(used, $"{button} did not open a dialog");
    }

    /// <summary>Clicks a button and returns the text of the message box it brings up, or null if there is none.</summary>
    public static string? ClickAndReadBox(UiTestHost.Session ui, Form form, string button)
    {
        ui.Messages.Clear();
        Click(form, button);
        string? text = ui.Messages.SingleOrDefault()?.Text;
        ui.Messages.Clear();
        return text;
    }

    // The click only returns once the modal window it opened is gone, so that window is handled from its
    // own message loop: `handle` is called there until it reports that it has found the window.
    private static void ClickAndMeanwhile(Form form, string button, Func<bool> handle)
    {
        using var poll = new System.Windows.Forms.Timer { Interval = 1 };
        poll.Tick += (_, _) =>
        {
            poll.Stop();
            if (!handle()) poll.Start();
        };
        poll.Start();
        Click(form, button);
    }
}

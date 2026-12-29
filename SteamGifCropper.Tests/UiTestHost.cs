using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GifProcessorApp;

namespace SteamGifCropper.Tests;

/// <summary>
/// Runs engine operations against the REAL main form: an STA thread with a message loop and a created
/// (but never shown) window handle. The operations marshal their UI updates exactly as they do in the
/// app, and WinForms' cross-thread checks are on, so touching a control from a worker thread fails the
/// test. Message boxes are captured instead of shown.
/// </summary>
internal static class UiTestHost
{
    public sealed record ShownMessage(string Text, string Caption, MessageBoxButtons Buttons, MessageBoxIcon Icon);

    public sealed class Session
    {
        public GifToolMainForm Form { get; init; } = null!;
        public List<ShownMessage> Messages { get; } = new();

        /// <summary>Completes when the first message box is closed.</summary>
        public Task<ShownMessage> FirstMessage => _first.Task;
        private readonly TaskCompletionSource<ShownMessage> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DialogResult Show(ShownMessage message)
        {
            lock (Messages) Messages.Add(message);
            Application.DoEvents(); // a real message box keeps the message loop running
            _first.TrySetResult(message);
            return Answer;
        }

        /// <summary>Answer given to every captured message box.</summary>
        public DialogResult Answer { get; set; } = DialogResult.Yes;

        public void AssertNoErrors() =>
            Assert.DoesNotContain(Messages, m => m.Icon == MessageBoxIcon.Error);
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    // The same text settings as Program.Main; they must be made before the first control exists.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void UseTheAppsTextSettings()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(System.Drawing.SystemFonts.MessageBoxFont!);
    }

    public static void Run(Func<Session, Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Control.CheckForIllegalCrossThreadCalls = true;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var form = new GifToolMainForm();
            _ = form.Handle;
            var session = new Session { Form = form };
            var previousHandler = WindowsThemeManager.MessageBoxHandler;
            WindowsThemeManager.MessageBoxHandler = (text, caption, buttons, icon) =>
                session.Show(new ShownMessage(text, caption, buttons, icon));

            async void Start()
            {
                try { await body(session); }
                catch (Exception ex) { failure = ex; }
                finally { Application.ExitThread(); }
            }

            try
            {
                form.BeginInvoke((Action)Start);
                Application.Run();
            }
            finally
            {
                WindowsThemeManager.MessageBoxHandler = previousHandler;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(Timeout), "UI test did not finish in time (blocked on a dialog?)");
        if (failure != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}

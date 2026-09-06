using System;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace SpeakFlow;

public partial class App : System.Windows.Application
{
    private Mutex? _instance;
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _activationWait;
    private bool _ownsMutex;
    internal bool StartMinimized { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UiText.Apply("zh-CN");
        if (e.Args.Contains("--self-test"))
        {
            int code = await SelfTests.RunAsync(e.Args);
            Shutdown(code);
            return;
        }
        string user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        string activationName = @"Local\SpeakFlow.Activate." + user;
        // Every contender holds the event before acquiring the mutex. The winner therefore
        // cannot miss a signal sent by a second launch during early startup.
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset, activationName);
        _instance = new Mutex(true, @"Local\SpeakFlow.Native." + user, out _ownsMutex);
        if (!_ownsMutex)
        {
            _activation.Set();
            Shutdown();
            return;
        }
        StartMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) || a.Equals("-StartMinimized", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow();
        MainWindow = window;
        _activationWait = ThreadPool.RegisterWaitForSingleObject(_activation, (_, _) => Dispatcher.BeginInvoke(window.RestoreFromTray), null, Timeout.Infinite, false);
        if (StartMinimized)
        {
            // Create the native handle and services without flashing the window.
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            await window.InitializeAsync();
        }
        else window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (MainWindow is MainWindow window) DrainForSessionEnd(window);
        base.OnSessionEnding(e);
        Shutdown();
    }

    internal static void DrainForSessionEnd(MainWindow window)
    {
        // SessionEnding is synchronous. Pump only for this bounded cancellation so
        // dispatcher continuations can restore the clipboard and finish staged writes.
        var cleanup = window.CancelAndDrainAsync(TimeSpan.FromSeconds(2));
        if (!cleanup.IsCompleted)
        {
            var frame = new DispatcherFrame();
            cleanup.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        cleanup.GetAwaiter().GetResult();
        window.PrepareExit();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        (MainWindow as MainWindow)?.PrepareExit();
        _activationWait?.Unregister(null);
        _activation?.Dispose();
        if (_ownsMutex) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}

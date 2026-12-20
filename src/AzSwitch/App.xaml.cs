using System.Windows;
using AzSwitch.Native;
using AzSwitch.Services;

namespace AzSwitch;

public partial class App : Application {
    private const string ShowEventName = "AzSwitch.ShowPanel";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Controller? _controller;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, "AzSwitch.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance) {
            // already running: ask that instance to show its panel instead
            try {
                using var existing = EventWaitHandle.OpenExisting(ShowEventName);
                // the panel closes when it is not in the foreground, which only this process, just started by the user, may hand over
                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                existing.Set();
            }
            catch (Exception) {
                // the other instance is only just starting, or out of reach; nothing else to do
            }

            _mutex = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) => {
            Log.Write("Unhandled exception", args.Exception);
            Dialog.Show("Something went wrong", args.Exception.Message);
            args.Handled = true;
        };

        _controller = new Controller();
        _tray = new TrayIcon(_controller, Shutdown);
        _controller.Start();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var showEvent = _showEvent;
        new Thread(() => {
            try {
                while (showEvent.WaitOne()) Dispatcher.BeginInvoke(_tray.OpenPanel);
            }
            catch (ObjectDisposedException) {
                // shutting down
            }
        }) { IsBackground = true, Name = "AzSwitch activation" }.Start();

        // `AzSwitch --open` shows the panel straight away (handy from a shortcut or a hotkey tool)
        if (e.Args.Contains("--open")) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, _tray.OpenPanel);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _controller?.Dispose();
        _showEvent?.Dispose();
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}

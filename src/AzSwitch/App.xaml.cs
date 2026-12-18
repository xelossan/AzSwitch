using System.Windows;
using AzSwitch.Services;

namespace AzSwitch;

public partial class App : Application {
    private Mutex? _mutex;
    private Controller? _controller;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, "AzSwitch.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance) {
            _mutex = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) => {
            Dialog.Show("Something went wrong", args.Exception.Message);
            args.Handled = true;
        };

        _controller = new Controller();
        _tray = new TrayIcon(_controller, Shutdown);
        _controller.Start();

        // `AzSwitch --open` shows the panel straight away (handy from a shortcut or a hotkey tool)
        if (e.Args.Contains("--open")) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, _tray.OpenPanel);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _controller?.Dispose();
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}

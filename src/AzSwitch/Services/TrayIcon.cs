using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using AzSwitch.Native;
using WinForms = System.Windows.Forms;

namespace AzSwitch.Services;

/// <summary>
/// The notification-area icon: the current tenant's badge with a dot for the session. Only the icon
/// itself comes from WinForms; the panel and the menu are WPF, so they follow the Fluent theme.
/// </summary>
internal sealed class TrayIcon : IDisposable {
    private readonly Controller _controller;
    private readonly Action _exit;
    private readonly WinForms.NotifyIcon _icon;
    private readonly Flyout _flyout;
    private readonly System.Drawing.Icon _appIcon;
    private System.Drawing.Icon? _image;
    private string _imageKey = "";

    public TrayIcon(Controller controller, Action exit)
    {
        _controller = controller;
        _exit = exit;

        using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/AzSwitch.ico"))!.Stream)
            _appIcon = new System.Drawing.Icon(stream);

        _icon = new WinForms.NotifyIcon { Visible = true, Text = "AzSwitch" };
        _flyout = new Flyout(controller, AppMenu);
        _flyout.WarmUp();

        // a click opens the panel, a click while it is open closes it
        _icon.MouseClick += (_, e) => Guard(() => {
            if (e.Button != WinForms.MouseButtons.Left) return;

            if (_flyout.IsOpen) {
                _flyout.Dismiss();
                return;
            }

            // the panel was dismissed by this very click, which was therefore meant to close it
            if (DateTime.UtcNow - Flyout.LastClosed < TimeSpan.FromMilliseconds(400)) return;

            _flyout.Open();
        });
        _icon.MouseUp += (_, e) => Guard(() => {
            if (e.Button != WinForms.MouseButtons.Right) return;

            var menu = AppMenu(true);
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        });

        controller.Changed += Update;
        controller.LoginNeeded += (title, text) => _icon.ShowBalloonTip(6000, title, text, WinForms.ToolTipIcon.Warning);
        Update();
    }

    public void OpenPanel()
    {
        if (!_flyout.IsOpen) _flyout.Open();
    }

    /// <summary>The application's own menu: on a right click, and behind the panel's ⋯ button.</summary>
    /// <param name="fromTray">Opened from the icon: it must take the foreground to close on a click elsewhere. From the panel it must not, or the panel would close.</param>
    private ContextMenu AppMenu(bool fromTray)
    {
        var autostart = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = Autostart.IsEnabled };
        autostart.Click += (_, _) => Autostart.Set(autostart.IsChecked);

        // the tray icon: the application's own, or the current tenant's badge
        var appStyle = new MenuItem { Header = "AzSwitch icon with status dot", IsCheckable = true, IsChecked = !_controller.BadgeIcon };
        appStyle.Click += (_, _) => _controller.BadgeIcon = false;
        var badgeStyle = new MenuItem { Header = "Current tenant's badge", IsCheckable = true, IsChecked = _controller.BadgeIcon };
        badgeStyle.Click += (_, _) => _controller.BadgeIcon = true;
        var iconStyle = new MenuItem { Header = "Tray icon", Items = { appStyle, badgeStyle } };

        var version = new MenuItem { Header = $"Version {typeof(TrayIcon).Assembly.GetName().Version?.ToString(3)}", IsEnabled = false };

        var menu = new ContextMenu {
            Items = {
                Ui.Item("Sign in to a tenant…", Ui.AddGlyph, () => _flyout.OpenLogin()),
                Ui.Item("Check all sessions", Ui.RefreshGlyph, _controller.Refresh),
                Ui.Item("Aliases and colors (settings.json)", null, () => {
                    _flyout.Dismiss();
                    _controller.OpenSettingsFile();
                }),
                iconStyle,
                autostart,
                new Separator(),
                version,
                Ui.Item("Exit", null, _exit)
            }
        };
        if (fromTray) menu.Opened += (_, _) => {
            // a popup of a background application does not close when the user clicks elsewhere
            // unless its window is the foreground one
            if (PresentationSource.FromVisual(menu) is HwndSource source) NativeMethods.SetForegroundWindow(source.Handle);
        };
        return menu;
    }

    private void Update()
    {
        var cur = _controller.Current;
        string badge, color, tip;
        AuthState state;

        if (cur is null) {
            (badge, color, state) = ("az", Icons.UnknownHex, AuthState.Unknown);
            tip = _controller.Subs.Count == 0 ? "AzSwitch · not signed in to the Azure CLI" : "AzSwitch · no default subscription";
        }
        else {
            var st = _controller.StatusOf(cur.GroupKey);
            badge = _controller.BadgeText(cur.TenantId);
            color = _controller.TenantColor(cur.TenantId);
            state = st.State == AuthState.Checking ? st.Settled : st.State;
            tip = $"{_controller.TenantLabel(cur.TenantId)}\n{cur.User}\n{Controller.SubLabel(cur)}\n{Controller.StatusText(st)}";
        }

        // the notification area cuts tooltips at 127 characters
        _icon.Text = tip.Length > 127 ? tip[..126] + "…" : tip;

        var useBadge = _controller.BadgeIcon && cur is not null;
        var key = useBadge ? $"badge|{badge}|{color}|{state}" : $"app|{state}";
        if (key == _imageKey) return;

        _imageKey = key;
        var old = _image;
        _image = useBadge ? Icons.TrayIcon(badge, color, state) : Icons.AppTrayIcon(_appIcon, state);
        _icon.Icon = _image;
        old?.Dispose();
    }

    /// <summary>
    /// The icon's events arrive through a WinForms window procedure, outside WPF's handler for
    /// unhandled exceptions; one escaping there would bring up the bare .NET crash dialog.
    /// </summary>
    private static void Guard(Action action)
    {
        try {
            action();
        }
        catch (Exception e) {
            Log.Write("Handling a tray icon click failed", e);
        }
    }

    public void Dispose()
    {
        _controller.Changed -= Update;
        _flyout.Close();
        _icon.Visible = false;
        _icon.Dispose();
        _image?.Dispose();
        _appIcon.Dispose();
    }
}

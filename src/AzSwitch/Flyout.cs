using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AzSwitch.Core;
using AzSwitch.Native;
using AzSwitch.Services;

namespace AzSwitch;

/// <summary>
/// The panel the tray icon opens: the current Azure CLI context, and every account × tenant to
/// switch to. It sits against the taskbar and hides when the user turns to anything else, like the
/// system flyouts. One window is made at start-up and only shown and hidden afterwards.
/// </summary>
internal sealed class Flyout : Window {
    private const int ScreenMargin = 12;

    /// <summary>The taskbar and its tray overflow: clicking them does not dismiss the panel (the tray icon toggles it itself).</summary>
    private static readonly HashSet<string> ShellTrayClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];

    private enum Side { Left, Top, Right, Bottom }

    private readonly Controller _controller;
    private readonly Func<bool, ContextMenu> _appMenu;
    private readonly StackPanel _current = new();
    private readonly StackPanel _rows = new();
    private readonly StackPanel _login;
    private readonly TextBox _tenantBox = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private NativeMethods.POINT _anchor;
    private IntPtr _openedOver;
    private ComboBox? _subscriptions;
    private bool _menuOpen;
    private bool _dirty;

    public Flyout(Controller controller, Func<bool, ContextMenu> appMenu)
    {
        _controller = controller;
        _appMenu = appMenu;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        Width = 380;
        SetResourceReference(BackgroundProperty, "FlyoutBackground");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        // header: title and the panel's own actions
        var title = new TextBlock { Text = "Azure CLI", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var refresh = Ui.IconButton(Ui.RefreshGlyph, "Check all sessions again");
        refresh.Click += (_, _) => _controller.Refresh();
        var add = Ui.IconButton(Ui.AddGlyph, "Sign in to a tenant…");
        add.Click += (_, _) => ToggleLogin(_login!.Visibility != Visibility.Visible);
        var more = Ui.IconButton(Ui.MoreGlyph, "More");
        more.Click += (_, _) => {
            var menu = _appMenu(false);
            menu.PlacementTarget = more;
            menu.Placement = PlacementMode.Bottom;
            TrackMenu(menu);
            menu.IsOpen = true;
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(refresh);
        buttons.Children.Add(add);
        buttons.Children.Add(more);

        var header = new DockPanel { Margin = new Thickness(2, 0, 0, 8) };
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        header.Children.Add(title);

        _login = BuildLogin();

        var scroll = new ScrollViewer {
            Content = _rows,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var content = new StackPanel { Margin = new Thickness(14, 10, 10, 14) };
        content.Children.Add(header);
        content.Children.Add(_login);
        content.Children.Add(_current);
        content.Children.Add(Ui.Caption("Accounts"));
        content.Children.Add(scroll);
        Content = content;

        SourceInitialized += (_, _) => {
            var round = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        };

        // the panel grows and shrinks with its content; it stays against the taskbar
        SizeChanged += (_, _) => {
            if (IsOpen) Place();
        };

        // decided after the activation change has fully played out, never from inside it
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != Handle && !IsOwn(foreground) && !IsShellTray(foreground)) Dismiss();
        });

        // Windows does not always let the panel take the focus; then it never hears that the user
        // went elsewhere, so the foreground window is watched as well
        _watch.Tick += (_, _) => {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != Handle && foreground != _openedOver && !IsOwn(foreground) && !IsShellTray(foreground)) Dismiss();
        };

        KeyDown += (_, e) => {
            if (e.Key == Key.Escape) Dismiss();
        };

        controller.Changed += () => {
            if (IsOpen) Rebuild();
        };
    }

    public bool IsOpen { get; private set; }

    /// <summary>When the panel was last dismissed, so that the click on the tray icon that dismissed it does not reopen it.</summary>
    public static DateTime LastClosed { get; private set; }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Shows the window once, invisibly and without the focus, so that its templates are loaded before the first click.</summary>
    public void WarmUp()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Cloak(true);
        Rebuild();
        ShowActivated = false;
        Show();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
            ShowActivated = true;
            if (!IsOpen) Hide();
        });
    }

    public void Open()
    {
        NativeMethods.GetCursorPos(out _anchor);
        _openedOver = NativeMethods.GetForegroundWindow();
        IsOpen = true;

        ToggleLogin(false);
        Rebuild();

        // kept invisible until it has settled on the clicked screen, at that screen's scaling
        new WindowInteropHelper(this).EnsureHandle();
        Cloak(true);
        Show();
        Place();
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
        _watch.Start();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
            if (!IsOpen) return;

            Place();
            Cloak(false);
        });

        // opening is a good moment to look again at sessions not checked for a while
        _ = _controller.CheckAllAsync(force: false);
    }

    /// <summary>Opens the panel, or keeps it open, with the sign-in box showing.</summary>
    public void OpenLogin()
    {
        if (!IsOpen) Open();
        ToggleLogin(true);
    }

    /// <summary>Hides the panel, after whatever event is being handled has finished.</summary>
    public void Dismiss()
    {
        if (!IsOpen) return;

        IsOpen = false;
        _watch.Stop();
        LastClosed = DateTime.UtcNow;
        Dispatcher.BeginInvoke(() => {
            if (!IsOpen) Hide();
        });
    }

    // ---------- content ----------

    private void Rebuild()
    {
        // a rebuild would close an open drop-down or menu under the user's pointer: done once it closes
        if (_menuOpen || _subscriptions?.IsDropDownOpen == true) {
            _dirty = true;
            return;
        }
        _dirty = false;

        BuildCurrent();

        _rows.Children.Clear();
        var current = _controller.Current;
        foreach (var group in _controller.Groups) _rows.Children.Add(BuildRow(group, current?.GroupKey == group.Key));

        if (_rows.Children.Count == 0) {
            _rows.Children.Add(new TextBlock {
                Text = "No account is signed in to the Azure CLI. Use + to sign in to a tenant.",
                TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(2, 0, 6, 4)
            });
        }
    }

    /// <summary>The card at the top: what `az` uses right now, and whether it works.</summary>
    private void BuildCurrent()
    {
        _current.Children.Clear();
        _subscriptions = null;

        var cur = _controller.Current;
        if (cur is null) {
            _current.Visibility = Visibility.Collapsed;
            return;
        }
        _current.Visibility = Visibility.Visible;

        var group = _controller.Groups.First(g => g.Key == cur.GroupKey);
        var st = _controller.StatusOf(cur.GroupKey);
        var label = _controller.TenantLabel(cur.TenantId);
        var domain = _controller.TenantDomain(cur.TenantId);

        var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (domain != null && !domain.Equals(label, StringComparison.OrdinalIgnoreCase))
            text.Children.Add(new TextBlock { Text = domain, Opacity = 0.7, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = cur.User, Opacity = 0.85, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        var top = new DockPanel();
        var badge = Ui.Badge(_controller.BadgeText(cur.TenantId), _controller.TenantColor(cur.TenantId), 40);
        DockPanel.SetDock(badge, Dock.Left);
        top.Children.Add(badge);
        top.Children.Add(text);

        var body = new StackPanel();
        body.Children.Add(top);

        // the subscription, when the account sees more than one entry in this tenant
        if (group.Subs.Count > 1) {
            _subscriptions = new ComboBox { Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var s in OrderSubs(group.Subs)) {
                var item = new ComboBoxItem { Content = SubContent(s), Tag = s, ToolTip = s.IsTenantLevel ? s.TenantId : s.Id };
                _subscriptions.Items.Add(item);
                if (s.IsDefault) _subscriptions.SelectedItem = item;
            }
            _subscriptions.SelectionChanged += (_, _) => {
                if (_subscriptions.SelectedItem is ComboBoxItem { Tag: AzSub s } && !s.IsDefault) _controller.SwitchTo(s);
            };
            _subscriptions.DropDownClosed += (_, _) => {
                if (_dirty) Dispatcher.BeginInvoke(Rebuild);
            };
            body.Children.Add(_subscriptions);
        }
        else {
            body.Children.Add(new TextBlock { Text = Controller.SubLabel(cur), Opacity = 0.85, Margin = new Thickness(52, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        }

        // the session's state, with the way out when it needs a login
        var status = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
        if (st.State == AuthState.LoginRequired) {
            var login = Ui.Accent(new Button { Content = "Sign in", Padding = new Thickness(14, 4, 14, 4) });
            login.Click += (_, _) => {
                Dismiss();
                _ = _controller.LoginAsync(cur.TenantId);
            };
            DockPanel.SetDock(login, Dock.Right);
            status.Children.Add(login);
        }
        var dot = Ui.Dot(st.State == AuthState.Checking ? st.Settled : st.State, 9);
        dot.Margin = new Thickness(2, 0, 8, 0);
        DockPanel.SetDock(dot, Dock.Left);
        status.Children.Add(dot);
        var statusText = new TextBlock {
            Text = Controller.StatusText(st), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = st.Error
        };
        if (st.State == AuthState.LoginRequired) statusText.Foreground = Ui.Brush(Icons.ProblemHex);
        else statusText.Opacity = 0.8;
        status.Children.Add(statusText);
        body.Children.Add(status);

        _current.Children.Add(Ui.Card(body));
    }

    /// <summary>One account in one tenant: a click switches to it, at the subscription used there last.</summary>
    private Border BuildRow(AccountGroup group, bool isCurrent)
    {
        var st = _controller.StatusOf(group.Key);
        var shown = st.State == AuthState.Checking ? st.Settled : st.State;
        var subCount = group.Subs.Count(s => !s.IsTenantLevel);

        var name = new TextBlock { Text = _controller.TenantLabel(group.TenantId), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock {
            Text = group.User + (subCount > 0 ? $" · {subCount} sub{(subCount == 1 ? "" : "s")}" : " · tenant level"),
            Opacity = 0.7, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (shown == AuthState.LoginRequired) {
            detail.Text = group.User + " · login required";
            detail.Foreground = Ui.Brush(Icons.ProblemHex);
            detail.Opacity = 1;
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(name);
        text.Children.Add(detail);

        var badge = Ui.Badge(_controller.BadgeText(group.TenantId), _controller.TenantColor(group.TenantId), 30);
        badge.VerticalAlignment = VerticalAlignment.Center;

        var more = Ui.IconButton(Ui.MoreGlyph, "More");
        more.Click += (_, _) => {
            var menu = RowMenu(group);
            menu.PlacementTarget = more;
            menu.Placement = PlacementMode.Bottom;
            TrackMenu(menu);
            menu.IsOpen = true;
        };

        var dot = Ui.Dot(shown);
        dot.Margin = new Thickness(0, 0, 4, 0);
        dot.ToolTip = Controller.StatusText(st) + (st.Error != null ? "\n" + st.Error : "");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(dot, 2);
        Grid.SetColumn(more, 3);
        grid.Children.Add(badge);
        grid.Children.Add(text);
        grid.Children.Add(dot);
        grid.Children.Add(more);

        // the current one is marked with an accent bar, like a selected item in the system's lists
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 10, 6, 10) };
        if (isCurrent) bar.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
        else bar.Background = Brushes.Transparent;

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        dock.Children.Add(bar);
        dock.Children.Add(grid);

        var row = new Border {
            Child = dock,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(0, 6, 2, 6),
            Margin = new Thickness(0, 1, 4, 1),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = $"{_controller.TenantDomain(group.TenantId) ?? group.TenantId}\nClick to switch · {Controller.SubLabel(_controller.PreferredFor(group))}"
        };
        void Highlight(bool on)
        {
            if (on || isCurrent) row.SetResourceReference(Border.BackgroundProperty, on ? "SubtleFillColorSecondaryBrush" : "SubtleFillColorTertiaryBrush");
            else row.Background = Brushes.Transparent;
        }
        Highlight(false);
        row.MouseEnter += (_, _) => Highlight(true);
        row.MouseLeave += (_, _) => Highlight(false);
        row.MouseLeftButtonUp += (_, e) => {
            if (e.Handled) return;
            e.Handled = true;
            if (!isCurrent) _controller.SwitchTo(_controller.PreferredFor(group));
        };
        return row;
    }

    private ContextMenu RowMenu(AccountGroup group)
    {
        var menu = new ContextMenu();

        // every subscription, so that one can be picked without switching first
        var subs = new MenuItem { Header = "Subscription" };
        foreach (var s in OrderSubs(group.Subs)) {
            var sub = s;
            var item = new MenuItem { Header = SubContent(s), IsCheckable = false, IsChecked = s.IsDefault };
            item.Click += (_, _) => _controller.SwitchTo(sub);
            subs.Items.Add(item);
        }
        menu.Items.Add(subs);
        menu.Items.Add(new Separator());

        menu.Items.Add(Ui.Item("Sign in again", Ui.KeyGlyph, () => {
            Dismiss();
            _ = _controller.LoginAsync(group.TenantId);
        }));
        menu.Items.Add(Ui.Item("Check session now", Ui.RefreshGlyph, () => _ = _controller.CheckGroupAsync(group, force: true)));
        menu.Items.Add(Ui.Item("Open Azure Portal in this tenant", Ui.GlobeGlyph, () => {
            Dismiss();
            Controller.OpenPortal(_controller.TenantDomain(group.TenantId) ?? group.TenantId);
        }));
        menu.Items.Add(Ui.Item("Copy tenant ID", Ui.CopyGlyph, () => {
            try {
                Clipboard.SetText(group.TenantId);
            }
            catch (Exception) {
                // the clipboard is busy: nothing to do
            }
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item($"Sign out {group.User}…", Ui.SignOutGlyph, () => {
            Dismiss();
            _ = _controller.LogoutAsync(group.User);
        }));
        return menu;
    }

    private static IEnumerable<AzSub> OrderSubs(IEnumerable<AzSub> subs) =>
        subs.OrderBy(s => s.IsTenantLevel ? 1 : 0)
            .ThenBy(s => s.IsEnabled ? 0 : 1)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>A subscription's name, with its short ID (names repeat) and whether it is disabled.</summary>
    private static UIElement SubContent(AzSub s)
    {
        var panel = new DockPanel { LastChildFill = true, MinWidth = 260 };
        if (!s.IsTenantLevel) {
            var id = new TextBlock { Text = Tenants.ShortId(s.Id), Opacity = 0.55, FontSize = 12, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(id, Dock.Right);
            panel.Children.Add(id);
        }
        var name = new TextBlock {
            Text = Controller.SubLabel(s) + (s.IsEnabled || s.IsTenantLevel ? "" : " (disabled)"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (!s.IsEnabled && !s.IsTenantLevel) name.Opacity = 0.6;
        panel.Children.Add(name);
        return panel;
    }

    private StackPanel BuildLogin()
    {
        var signIn = Ui.Accent(new Button { Content = "Sign in", Padding = new Thickness(14, 4, 14, 4) });
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };

        void Go()
        {
            var tenant = _tenantBox.Text;
            ToggleLogin(false);
            Dismiss();
            _ = _controller.LoginAsync(tenant);
        }
        signIn.Click += (_, _) => Go();
        cancel.Click += (_, _) => ToggleLogin(false);
        _tenantBox.KeyDown += (_, e) => {
            if (e.Key == Key.Enter) Go();
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(signIn);
        buttons.Children.Add(cancel);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Sign in to a tenant", FontWeight = FontWeights.SemiBold });
        body.Children.Add(new TextBlock {
            Text = "Domain or tenant ID, e.g. contoso.com. Leave empty for the account's home tenant. A console opens for az login.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 2, 0, 4)
        });
        body.Children.Add(_tenantBox);
        body.Children.Add(buttons);

        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        panel.Children.Add(Ui.Card(body));
        return panel;
    }

    private void ToggleLogin(bool show)
    {
        _login.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) {
            _tenantBox.Text = "";
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _tenantBox.Focus());
        }
    }

    private void TrackMenu(ContextMenu menu)
    {
        _menuOpen = true;
        menu.Closed += (_, _) => {
            _menuOpen = false;
            if (_dirty && IsOpen) Dispatcher.BeginInvoke(Rebuild);
        };
    }

    // ---------- placement ----------

    private void Cloak(bool cloak)
    {
        var value = cloak ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_CLOAK, ref value, sizeof(int));
    }

    /// <summary>A window of this application: a menu or a drop-down opened from the panel, which belongs to it.</summary>
    private static bool IsOwn(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == Environment.ProcessId;
    }

    private static bool IsShellTray(IntPtr hwnd)
    {
        // nothing has the focus for a moment while it passes between windows
        if (hwnd == IntPtr.Zero) return true;

        var name = new StringBuilder(64);
        NativeMethods.GetClassName(hwnd, name, name.Capacity);
        return ShellTrayClasses.Contains(name.ToString());
    }

    private NativeMethods.MONITORINFO MonitorInfo()
    {
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromPoint(_anchor, NativeMethods.MONITOR_DEFAULTTONEAREST), ref info);
        return info;
    }

    /// <summary>
    /// Puts the panel against the taskbar, wherever it is, next to where the tray icon was clicked.
    /// Done in physical pixels: WPF's own coordinates are unreliable across screens with different scaling.
    /// </summary>
    private void Place()
    {
        var handle = Handle;
        if (handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out var rect)) return;

        var info = MonitorInfo();
        var work = info.rcWork;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;

        var alongX = Math.Clamp(_anchor.X - width / 2, work.Left + ScreenMargin, Math.Max(work.Left + ScreenMargin, work.Right - width - ScreenMargin));
        var alongY = Math.Clamp(_anchor.Y - height / 2, work.Top + ScreenMargin, Math.Max(work.Top + ScreenMargin, work.Bottom - height - ScreenMargin));

        var (x, y) = TaskbarSide(info) switch {
            Side.Left => (work.Left + ScreenMargin, alongY),
            Side.Right => (work.Right - width - ScreenMargin, alongY),
            Side.Top => (alongX, work.Top + ScreenMargin),
            _ => (alongX, work.Bottom - height - ScreenMargin)
        };

        if (x != rect.Left || y != rect.Top) {
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// The taskbar takes its room out of the work area, so it is on a side where the work area falls
    /// short of the screen. An auto-hiding taskbar takes no room; then it is the side the click was nearest to.
    /// </summary>
    private Side TaskbarSide(NativeMethods.MONITORINFO info)
    {
        var screen = info.rcMonitor;
        var work = info.rcWork;

        var sides = new List<(Side Side, int Distance, bool Reserved)> {
            (Side.Left, _anchor.X - screen.Left, work.Left > screen.Left),
            (Side.Right, screen.Right - _anchor.X, work.Right < screen.Right),
            (Side.Top, _anchor.Y - screen.Top, work.Top > screen.Top),
            (Side.Bottom, screen.Bottom - _anchor.Y, work.Bottom < screen.Bottom)
        };

        var reserved = sides.Where(s => s.Reserved).ToList();
        return (reserved.Count > 0 ? reserved : sides).MinBy(s => s.Distance).Side;
    }
}

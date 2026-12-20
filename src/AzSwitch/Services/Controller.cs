using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using AzSwitch.Core;

namespace AzSwitch.Services;

internal sealed class GroupStatus {
    public AuthState State = AuthState.Unknown;

    /// <summary>The last finished result, shown while a new check runs so the icon does not flicker.</summary>
    public AuthState Settled = AuthState.Unknown;

    public DateTime CheckedAt;
    public string? Error;
}

/// <summary>One account in one tenant, with the subscriptions it sees there.</summary>
internal sealed record AccountGroup(string Key, string TenantId, string User, IReadOnlyList<AzSub> Subs);

/// <summary>
/// The state behind the tray icon and its panel: the Azure CLI profile, which account × tenant
/// sessions are alive, and the actions on them. Everything runs on the WPF dispatcher.
/// </summary>
internal sealed class Controller : IDisposable {
    private static readonly TimeSpan PeriodicCheck = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private readonly AzProfileStore _profile = new();
    private readonly SettingsStore _settings = new();
    private readonly Dictionary<string, GroupStatus> _status = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _azGate = new(3);
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _periodic = new() { Interval = PeriodicCheck };
    private Dictionary<string, string> _colors = new(StringComparer.OrdinalIgnoreCase);
    private string _colorsFor = "";
    private FileSystemWatcher? _watcher;

    public Controller()
    {
        _settings.Load();
        _debounce.Tick += (_, _) => {
            _debounce.Stop();
            Reload();
        };
        _periodic.Tick += (_, _) => _ = CheckAllAsync(force: true);
    }

    /// <summary>Anything shown changed.</summary>
    public event Action? Changed;

    /// <summary>The current context needs a login (title, message), for a notification.</summary>
    public event Action<string, string>? LoginNeeded;

    public IReadOnlyList<AzSub> Subs { get; private set; } = [];

    public AzSub? Current => Subs.FirstOrDefault(s => s.IsDefault);

    public IReadOnlyList<AccountGroup> Groups =>
        Subs.GroupBy(s => s.GroupKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AccountGroup(g.Key, g.First().TenantId, g.First().User, g.ToList()))
            .OrderBy(g => TenantLabel(g.TenantId), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.User, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public string SettingsPath => _settings.FilePath;

    /// <summary>The tray icon shows the current tenant's badge rather than the application's icon.</summary>
    public bool BadgeIcon
    {
        get => string.Equals(_settings.Current.IconStyle, "Badge", StringComparison.OrdinalIgnoreCase);
        set {
            _settings.Current.IconStyle = value ? "Badge" : "App";
            _settings.Save();
            Changed?.Invoke();
        }
    }

    public void Start()
    {
        StartWatcher();
        Reload();
        _periodic.Start();
        _ = CheckAllAsync(force: true);
    }

    // ---------- labels ----------

    public GroupStatus StatusOf(string groupKey)
    {
        if (!_status.TryGetValue(groupKey, out var st)) _status[groupKey] = st = new GroupStatus();
        return st;
    }

    public string TenantLabel(string tenantId) => Tenants.Label(tenantId, Info(tenantId));

    public string? TenantDomain(string tenantId) => Info(tenantId)?.DefaultDomain;

    public string BadgeText(string tenantId) => Tenants.Badge(Info(tenantId));

    /// <summary>A tenant's color; the colors of all signed-in tenants are worked out together, so that they differ.</summary>
    public string TenantColor(string tenantId)
    {
        var ids = Subs.Select(s => s.TenantId).Append(tenantId).Select(t => t.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal);
        var key = string.Join("|", ids) + "|" + string.Join("|", _settings.Current.Tenants.Select(t => t.Key + "=" + t.Value.Color));
        if (key != _colorsFor) {
            _colorsFor = key;
            _colors = Tenants.AssignColors(ids, _settings.Current.Tenants);
        }
        return _colors[tenantId];
    }

    private TenantInfo? Info(string tenantId) => _settings.Current.Tenants.GetValueOrDefault(tenantId);

    public static string SubLabel(AzSub s) => s.IsTenantLevel ? "Tenant level (no subscription)" : s.Name;

    public static string StatusText(GroupStatus st) => st.State switch {
        AuthState.Ok => $"Signed in · checked {st.CheckedAt:HH:mm}",
        AuthState.LoginRequired => "Login required",
        AuthState.Checking => "Checking…",
        _ => "Not checked yet"
    };


    // ---------- profile ----------

    private void Reload()
    {
        try {
            Subs = _profile.Load();
        }
        catch (Exception e) {
            Log.Write("Reading the Azure CLI profile failed", e);
        }
        Changed?.Invoke();
    }

    private void StartWatcher()
    {
        if (!Directory.Exists(_profile.ConfigDir)) return;

        // `az account set`, `az login` and `az logout` in a terminal all rewrite this file
        _watcher = new FileSystemWatcher(_profile.ConfigDir, "azureProfile.json") {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true
        };
        void OnChange(object? s, FileSystemEventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() => {
            _debounce.Stop();
            _debounce.Start();
        });
        _watcher.Changed += OnChange;
        _watcher.Created += OnChange;
        _watcher.Renamed += (s, e) => OnChange(s, e);
    }

    public AzSub PreferredFor(AccountGroup group)
    {
        var list = group.Subs;
        if (_settings.Current.LastSubscription.TryGetValue(group.Key, out var lastId)
            && list.FirstOrDefault(s => s.Id.Equals(lastId, StringComparison.OrdinalIgnoreCase)) is { } last)
            return last;

        return list.FirstOrDefault(s => s.IsDefault)
            ?? list.FirstOrDefault(s => s.IsEnabled && !s.IsTenantLevel)
            ?? list[0];
    }

    // ---------- actions ----------

    public void SwitchTo(AzSub sub)
    {
        try {
            _profile.SetDefault(sub);
            _settings.Current.LastSubscription[sub.GroupKey] = sub.Id;
            _settings.Save();
        }
        catch (Exception e) {
            Dialog.Show("Switching failed", e.Message);
            return;
        }

        Reload();
        if (Groups.FirstOrDefault(g => g.Key == sub.GroupKey) is { } group) _ = CheckGroupAsync(group, force: false);
    }

    public async Task LoginAsync(string? tenant)
    {
        var args = "login --allow-no-subscriptions" + (string.IsNullOrWhiteSpace(tenant) ? "" : $" --tenant \"{tenant.Trim()}\"");
        await AzCli.RunInConsoleAsync(args);
        Reload();
        await CheckAllAsync(force: true);
    }

    public async Task LogoutAsync(string user)
    {
        if (!Dialog.Ask($"Sign out {user}?",
                "The account and all its subscriptions are removed from the Azure CLI, in every tenant, and its tokens are cleared. " +
                "To use it again, sign in to a tenant with +.",
                "Sign out")) return;

        await AzCli.RunAsync($"logout --username \"{user}\"", TimeSpan.FromSeconds(60));
        Reload();
    }

    public void Refresh()
    {
        Reload();
        _ = CheckAllAsync(force: true);
    }

    public void OpenSettingsFile()
    {
        // every tenant in the file, so that there is an entry to put an alias or color on
        foreach (var tid in Subs.Select(s => s.TenantId).Distinct(StringComparer.OrdinalIgnoreCase)) _settings.Tenant(tid);
        _settings.Save();

        var editor = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_settings.FilePath}\"") { UseShellExecute = true });
        editor?.WaitForExitAsync().ContinueWith(_ => Application.Current?.Dispatcher.BeginInvoke(() => {
            _settings.Load();
            Changed?.Invoke();
        }));
    }

    public static void OpenPortal(string tenantDomainOrId) =>
        Process.Start(new ProcessStartInfo($"https://portal.azure.com/#@{tenantDomainOrId}") { UseShellExecute = true });

    // ---------- session checks ----------

    public async Task CheckAllAsync(bool force) => await Task.WhenAll(Groups.Select(g => CheckGroupAsync(g, force)));

    public async Task CheckGroupAsync(AccountGroup group, bool force)
    {
        var st = StatusOf(group.Key);
        if (st.State == AuthState.Checking) return;
        if (!force && st.State != AuthState.Unknown && DateTime.Now - st.CheckedAt < StaleAfter) return;

        st.State = AuthState.Checking;
        Changed?.Invoke();

        // an enabled subscription: a disabled one may refuse tokens though the session is alive
        var probe = group.Subs.FirstOrDefault(s => s.IsEnabled && !s.IsTenantLevel)
            ?? group.Subs.FirstOrDefault(s => s.IsTenantLevel)
            ?? group.Subs[0];

        await _azGate.WaitAsync();
        try {
            var (token, error) = await AzCli.GetTokenAsync(probe);
            st.CheckedAt = DateTime.Now;
            if (token is null) {
                var wasProblem = st.Settled == AuthState.LoginRequired;
                st.State = st.Settled = AuthState.LoginRequired;
                st.Error = error;
                if (!wasProblem && Current?.GroupKey == group.Key)
                    LoginNeeded?.Invoke("Azure CLI login required", $"{TenantLabel(group.TenantId)} · {group.User}\n{error}");
            }
            else {
                st.State = st.Settled = AuthState.Ok;
                st.Error = null;
                await ResolveTenantNamesAsync(token, group.TenantId);
            }
        }
        catch (Exception e) {
            st.State = st.Settled;
            st.Error = e.Message;
        }
        finally {
            _azGate.Release();
            Changed?.Invoke();
        }
    }

    private async Task ResolveTenantNamesAsync(string token, string tenantId)
    {
        var known = _settings.Current.Tenants.GetValueOrDefault(tenantId);
        if (known?.DisplayName is not null || known?.DefaultDomain is not null) return;

        try {
            var changed = false;
            foreach (var t in await AzCli.GetTenantsAsync(token)) {
                var info = _settings.Tenant(t.TenantId);
                if (info.DisplayName is null && t.DisplayName is not null) {
                    info.DisplayName = t.DisplayName;
                    changed = true;
                }
                if (info.DefaultDomain is null && t.DefaultDomain is not null) {
                    info.DefaultDomain = t.DefaultDomain;
                    changed = true;
                }
            }
            if (changed) _settings.Save();
        }
        catch (Exception e) {
            Log.Write("Looking up tenant names failed", e);
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _periodic.Stop();
        _debounce.Stop();
    }
}

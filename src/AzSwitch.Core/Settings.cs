using System.Text.Json;

namespace AzSwitch.Core;

public sealed class TenantInfo {
    /// <summary>Found out from Azure (ARM /tenants).</summary>
    public string? DisplayName { get; set; }

    public string? DefaultDomain { get; set; }

    /// <summary>The user's own choices, made by editing settings.json.</summary>
    public string? Alias { get; set; }

    public string? Badge { get; set; }

    public string? Color { get; set; }
}

public sealed class Settings {
    /// <summary>How the tray icon looks: "App" (AzSwitch's icon with a status dot) or "Badge" (the current tenant's letters and color).</summary>
    public string IconStyle { get; set; } = "App";

    /// <summary>Account × tenant (<see cref="AzSub.GroupKey"/>) → the subscription last used there.</summary>
    public Dictionary<string, string> LastSubscription { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tenant ID → what is known about it.</summary>
    public Dictionary<string, TenantInfo> Tenants { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>%APPDATA%\AzSwitch\settings.json.</summary>
public sealed class SettingsStore {
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public SettingsStore(string? dir = null)
    {
        Dir = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzSwitch");
    }

    public string Dir { get; }

    public string FilePath => Path.Combine(Dir, "settings.json");

    public Settings Current { get; private set; } = new();

    public void Load()
    {
        try {
            if (!File.Exists(FilePath)) return;

            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options) ?? new Settings();

            // the deserializer makes plain dictionaries: IDs are compared without regard to case
            s.LastSubscription = new Dictionary<string, string>(s.LastSubscription ?? [], StringComparer.OrdinalIgnoreCase);
            s.Tenants = new Dictionary<string, TenantInfo>(s.Tenants ?? [], StringComparer.OrdinalIgnoreCase);
            s.IconStyle ??= "App";
            Current = s;
        }
        catch (Exception) {
            // an unreadable file (a typo made while editing it) is not worth stopping for
            Current = new Settings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Options));
    }

    public TenantInfo Tenant(string tenantId)
    {
        if (!Current.Tenants.TryGetValue(tenantId, out var t)) Current.Tenants[tenantId] = t = new TenantInfo();
        return t;
    }
}

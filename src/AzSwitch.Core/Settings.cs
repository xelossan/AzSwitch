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

    public static readonly string DefaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AzSwitch");

    public SettingsStore(string? dir = null)
    {
        Dir = dir ?? DefaultDir;
    }

    public string Dir { get; }

    public string FilePath => Path.Combine(Dir, "settings.json");

    public Settings Current { get; private set; } = new();

    /// <summary>
    /// Loads the settings. An unreadable file (a typo made while editing it) is set aside as *.broken,
    /// and the settings loaded before, if any, stay in use.
    /// </summary>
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
            try {
                File.Copy(FilePath, FilePath + ".broken", overwrite: true);
            }
            catch (Exception) {
                // nothing more we can do
            }
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);

        // write-then-rename so a crash mid-write cannot leave a truncated file behind
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Current, Options));
        File.Move(temp, FilePath, overwrite: true);
    }

    public TenantInfo Tenant(string tenantId)
    {
        if (!Current.Tenants.TryGetValue(tenantId, out var t)) Current.Tenants[tenantId] = t = new TenantInfo();
        return t;
    }
}

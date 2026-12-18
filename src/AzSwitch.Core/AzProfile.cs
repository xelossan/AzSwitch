using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzSwitch.Core;

/// <summary>One entry of azureProfile.json "subscriptions": a subscription, or a tenant-level account.</summary>
public sealed record AzSub(string Id, string Name, string State, string User, string TenantId, bool IsDefault) {
    public const string TenantLevelName = "N/A(tenant level account)";

    public bool IsTenantLevel => Name == TenantLevelName || string.Equals(Id, TenantId, StringComparison.OrdinalIgnoreCase);
    public bool IsEnabled => string.Equals(State, "Enabled", StringComparison.OrdinalIgnoreCase);
    public string GroupKey => GroupKeyOf(User, TenantId);

    public static string GroupKeyOf(string user, string tenantId) => $"{user.ToLowerInvariant()}|{tenantId.ToLowerInvariant()}";
}

/// <summary>Reads and writes the Azure CLI profile directly: the same file `az account set` changes.</summary>
public sealed class AzProfileStore {
    public AzProfileStore(string? configDir = null)
    {
        ConfigDir = configDir
            ?? (Environment.GetEnvironmentVariable("AZURE_CONFIG_DIR") is { Length: > 0 } d
                ? d
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".azure"));
    }

    public string ConfigDir { get; }

    public string ProfilePath => Path.Combine(ConfigDir, "azureProfile.json");

    public List<AzSub> Load()
    {
        var root = ReadRoot(out _);
        var result = new List<AzSub>();
        if (root?["subscriptions"] is not JsonArray subs) return result;

        foreach (var n in subs) {
            if (n is not JsonObject o) continue;

            result.Add(new AzSub(
                Id: Str(o["id"]),
                Name: Str(o["name"]),
                State: Str(o["state"]),
                User: Str(o["user"]?["name"]),
                TenantId: Str(o["tenantId"]),
                IsDefault: o["isDefault"] is JsonValue v && v.TryGetValue<bool>(out var b) && b));
        }
        return result;
    }

    /// <summary>
    /// Marks exactly one entry as the default, matched by id, user and tenant: the same subscription
    /// can be listed once for every account that sees it. Everything else in the file is kept as it is.
    /// </summary>
    public void SetDefault(AzSub target)
    {
        var root = ReadRoot(out var hadBom) ?? throw new InvalidOperationException("azureProfile.json was not found or is not valid.");
        if (root["subscriptions"] is not JsonArray subs) throw new InvalidOperationException("The profile lists no subscriptions.");

        var found = false;
        foreach (var n in subs) {
            if (n is not JsonObject o) continue;

            var match = !found
                && Eq(Str(o["id"]), target.Id)
                && Eq(Str(o["user"]?["name"]), target.User)
                && Eq(Str(o["tenantId"]), target.TenantId);
            o["isDefault"] = match;
            found |= match;
        }
        if (!found) throw new InvalidOperationException("The chosen subscription is no longer in the Azure CLI profile.");

        var json = root.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        // written next to it and moved over it, so that az never reads half a file
        var temporary = ProfilePath + ".azswitch.tmp";
        File.WriteAllText(temporary, json, new UTF8Encoding(hadBom));
        File.Move(temporary, ProfilePath, overwrite: true);
    }

    private JsonNode? ReadRoot(out bool hadBom)
    {
        hadBom = false;
        if (!File.Exists(ProfilePath)) return null;

        // az may be writing it at this very moment
        for (var attempt = 0;; attempt++) {
            try {
                var bytes = File.ReadAllBytes(ProfilePath);
                hadBom = bytes is [0xEF, 0xBB, 0xBF, ..];
                var start = hadBom ? 3 : 0;
                return JsonNode.Parse(Encoding.UTF8.GetString(bytes, start, bytes.Length - start));
            }
            catch (Exception) when (attempt < 5) {
                Thread.Sleep(100);
            }
        }
    }

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

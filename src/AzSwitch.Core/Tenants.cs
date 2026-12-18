using System.Text.RegularExpressions;

namespace AzSwitch.Core;

/// <summary>How a tenant is named and told apart in the panel and the tray: its label, its badge letters, its color.</summary>
public static partial class Tenants {
    public static readonly string[] Palette = [
        "#0F6CBD", // blue
        "#C239B3", // magenta
        "#0B7A75", // teal
        "#CA5010", // orange
        "#5C2E91", // purple
        "#107C10", // green
        "#A4262C", // red
        "#4F6BED"  // indigo
    ];

    /// <summary>The user's alias, else the tenant's name, else its domain, else the start of its ID.</summary>
    public static string Label(string tenantId, TenantInfo? info) =>
        FirstNonEmpty(info?.Alias, info?.DisplayName?.Trim(), info?.DefaultDomain) ?? ShortId(tenantId);

    /// <summary>Up to three letters: the user's own, else a short alias, else the first two letters of the domain or name.</summary>
    public static string Badge(TenantInfo? info)
    {
        if (!string.IsNullOrWhiteSpace(info?.Badge)) {
            var b = info.Badge.Trim();
            return b[..Math.Min(3, b.Length)].ToUpperInvariant();
        }
        if (!string.IsNullOrWhiteSpace(info?.Alias) && info.Alias.Trim().Length <= 3) return info.Alias.Trim().ToUpperInvariant();

        var source = FirstNonEmpty(info?.DefaultDomain?.Split('.')[0], info?.DisplayName, info?.Alias);
        var letters = source is null ? "" : new string(source.Where(char.IsLetterOrDigit).Take(2).ToArray());
        return letters.Length == 0 ? "?" : letters.ToUpperInvariant();
    }

    /// <summary>
    /// A color for every tenant: the user's choice where there is one, otherwise one of the palette.
    /// Each tenant starts from a palette color given by its ID, so that it keeps it from run to run,
    /// and moves on to the next one free while the palette lasts, so that no two look alike.
    /// </summary>
    public static Dictionary<string, string> AssignColors(IEnumerable<string> tenantIds, IReadOnlyDictionary<string, TenantInfo> infos)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = tenantIds.Select(t => t.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).ToList();

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids) {
            if (IsColor(infos.GetValueOrDefault(id)?.Color, out var chosen)) {
                result[id] = chosen;
                used.Add(chosen);
            }
        }

        foreach (var id in ids.Where(id => !result.ContainsKey(id))) {
            var start = PaletteIndex(id);
            var pick = Enumerable.Range(0, Palette.Length)
                .Select(i => Palette[(start + i) % Palette.Length])
                .FirstOrDefault(c => !used.Contains(c)) ?? Palette[start];
            used.Add(pick);
            result[id] = pick;
        }
        return result;
    }

    /// <summary>The palette color a tenant starts from: a stable hash of its ID (string.GetHashCode differs between runs).</summary>
    public static int PaletteIndex(string tenantId)
    {
        var h = 0;
        foreach (var c in tenantId.ToLowerInvariant()) h = unchecked(h * 31 + c);
        return (int) ((uint) h % Palette.Length);
    }

    public static string ShortId(string id) => id.Length > 8 ? id[..8] : id;

    private static bool IsColor(string? value, out string color)
    {
        color = value?.Trim() ?? "";
        return HexColor().IsMatch(color);
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    [GeneratedRegex("^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex HexColor();
}

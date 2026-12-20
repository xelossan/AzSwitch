using AzSwitch.Core;

namespace AzSwitch.Tests;

public class TenantsAndSettingsTests {
    [Fact]
    public void Label_prefers_alias_then_name_then_domain_then_short_id()
    {
        const string id = "0123456789abcdef";

        Assert.Equal("Work", Tenants.Label(id, new TenantInfo { Alias = "Work", DisplayName = "Contoso Ltd", DefaultDomain = "contoso.com" }));
        Assert.Equal("Contoso Ltd", Tenants.Label(id, new TenantInfo { DisplayName = " Contoso Ltd ", DefaultDomain = "contoso.com" }));
        Assert.Equal("contoso.com", Tenants.Label(id, new TenantInfo { DefaultDomain = "contoso.com" }));
        Assert.Equal("01234567", Tenants.Label(id, null));
    }

    [Fact]
    public void Badge_uses_own_letters_short_alias_or_domain()
    {
        Assert.Equal("XYZ", Tenants.Badge(new TenantInfo { Badge = "xyzw", DefaultDomain = "contoso.com" }));
        Assert.Equal("MF", Tenants.Badge(new TenantInfo { Alias = "mf", DefaultDomain = "contoso.com" }));
        Assert.Equal("CO", Tenants.Badge(new TenantInfo { Alias = "Contoso Work", DefaultDomain = "contoso.com" }));
        Assert.Equal("FA", Tenants.Badge(new TenantInfo { DisplayName = "Fabrikam" }));
        Assert.Equal("?", Tenants.Badge(null));
    }

    [Fact]
    public void Colors_differ_while_the_palette_lasts_and_stay_the_same_between_runs()
    {
        var ids = Enumerable.Range(0, Tenants.Palette.Length).Select(i => $"{i:x8}-0000-0000-0000-000000000000").ToList();

        var colors = Tenants.AssignColors(ids, new Dictionary<string, TenantInfo>());
        Assert.Equal(ids.Count, colors.Values.Distinct().Count());

        var again = Tenants.AssignColors(ids.AsEnumerable().Reverse(), new Dictionary<string, TenantInfo>());
        Assert.All(ids, id => Assert.Equal(colors[id], again[id]));
    }

    [Fact]
    public void A_chosen_color_is_kept_and_taken_out_of_the_palette()
    {
        var a = "aaaaaaaa-0000-0000-0000-000000000000";
        var b = "bbbbbbbb-0000-0000-0000-000000000000";
        var bsOwn = Tenants.Palette[Tenants.PaletteIndex(b)];
        var infos = new Dictionary<string, TenantInfo>(StringComparer.OrdinalIgnoreCase) { [a] = new() { Color = bsOwn } };

        var colors = Tenants.AssignColors([a, b], infos);

        Assert.Equal(bsOwn, colors[a]);
        Assert.NotEqual(bsOwn, colors[b]);
    }

    [Fact]
    public void A_color_that_is_not_a_color_is_ignored()
    {
        var a = "aaaaaaaa-0000-0000-0000-000000000000";
        var infos = new Dictionary<string, TenantInfo>(StringComparer.OrdinalIgnoreCase) { [a] = new() { Color = "reddish" } };

        Assert.Contains(Tenants.AssignColors([a], infos)[a], Tenants.Palette);
    }

    [Fact]
    public void Settings_survive_a_round_trip_and_compare_ids_without_case()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AzSwitch.Tests." + Guid.NewGuid().ToString("N"));
        try {
            var store = new SettingsStore(dir);
            store.Tenant("ABC").Alias = "Work";
            store.Current.LastSubscription["User|ABC"] = "sub";
            store.Current.IconStyle = "Badge";
            store.Save();

            var loaded = new SettingsStore(dir);
            loaded.Load();
            Assert.Equal("Work", loaded.Current.Tenants["abc"].Alias);
            Assert.Equal("sub", loaded.Current.LastSubscription["user|abc"]);
            Assert.Equal("Badge", loaded.Current.IconStyle);
        }
        finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Broken_settings_file_falls_back_to_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AzSwitch.Tests." + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ \"Tenants\": { oops");

            var store = new SettingsStore(dir);
            store.Load();
            Assert.Equal("App", store.Current.IconStyle);
            Assert.Empty(store.Current.Tenants);
        }
        finally {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_typo_made_while_editing_loses_neither_the_edit_nor_the_settings_in_use()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AzSwitch.Tests." + Guid.NewGuid().ToString("N"));
        try {
            var store = new SettingsStore(dir);
            store.Tenant("abc").Alias = "Work";
            store.Save();

            const string edited = "{ \"Tenants\": { \"abc\": { \"Alias\": \"Client\" }";
            File.WriteAllText(store.FilePath, edited);
            store.Load();
            store.Save();

            Assert.Equal(edited, File.ReadAllText(store.FilePath + ".broken"));
            var loaded = new SettingsStore(dir);
            loaded.Load();
            Assert.Equal("Work", loaded.Current.Tenants["abc"].Alias);
            Assert.False(File.Exists(store.FilePath + ".tmp"));
        }
        finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}

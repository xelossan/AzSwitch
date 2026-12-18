using System.Text;
using System.Text.Json.Nodes;
using AzSwitch.Core;

namespace AzSwitch.Tests;

public sealed class AzProfileStoreTests : IDisposable {
    private const string TenantA = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string TenantB = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string Shared = "11111111-0000-0000-0000-00000000000s";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AzSwitch.Tests." + Guid.NewGuid().ToString("N"));

    public AzProfileStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string ProfilePath => Path.Combine(_dir, "azureProfile.json");

    /// <summary>A profile like the one az writes: the same subscription seen by two accounts, a tenant-level entry, and fields AzSwitch knows nothing about.</summary>
    private void WriteProfile(bool bom = true)
    {
        var json = $$"""
            {"installationId": "keep-me", "subscriptions": [
              {"id": "{{Shared}}", "name": "Shared", "state": "Enabled", "user": {"name": "alice@a.example", "type": "user"}, "isDefault": true, "tenantId": "{{TenantA}}", "environmentName": "AzureCloud", "managedByTenants": []},
              {"id": "{{Shared}}", "name": "Shared", "state": "Enabled", "user": {"name": "bob@b.example", "type": "user"}, "isDefault": false, "tenantId": "{{TenantA}}", "environmentName": "AzureCloud"},
              {"id": "{{TenantB}}", "name": "N/A(tenant level account)", "state": "Enabled", "user": {"name": "bob@b.example", "type": "user"}, "isDefault": false, "tenantId": "{{TenantB}}", "environmentName": "AzureCloud"},
              {"id": "22222222-0000-0000-0000-000000000000", "name": "Zażółć", "state": "Disabled", "user": {"name": "alice@a.example", "type": "user"}, "isDefault": false, "tenantId": "{{TenantA}}", "environmentName": "AzureCloud"}
            ]}
            """;
        File.WriteAllText(ProfilePath, json, new UTF8Encoding(bom));
    }

    [Fact]
    public void Loads_every_entry_with_its_account_and_state()
    {
        WriteProfile();
        var subs = new AzProfileStore(_dir).Load();

        Assert.Equal(4, subs.Count);
        Assert.Single(subs, s => s.IsDefault);
        Assert.True(subs[0].IsDefault && subs[0].User == "alice@a.example");
        Assert.True(subs[2].IsTenantLevel);
        Assert.False(subs[3].IsEnabled);
        Assert.Equal("Zażółć", subs[3].Name);
    }

    [Fact]
    public void A_missing_profile_is_empty()
    {
        Assert.Empty(new AzProfileStore(_dir).Load());
    }

    [Fact]
    public void Default_moves_to_the_exact_account_when_two_see_the_same_subscription()
    {
        WriteProfile();
        var store = new AzProfileStore(_dir);
        var bobs = store.Load().Single(s => s.Id == Shared && s.User == "bob@b.example");

        store.SetDefault(bobs);

        var subs = store.Load();
        var current = Assert.Single(subs, s => s.IsDefault);
        Assert.Equal("bob@b.example", current.User);
        Assert.Equal(Shared, current.Id);
    }

    [Fact]
    public void Switching_keeps_everything_else_in_the_file()
    {
        WriteProfile(bom: true);
        var store = new AzProfileStore(_dir);
        store.SetDefault(store.Load().Single(s => s.IsTenantLevel));

        var bytes = File.ReadAllBytes(ProfilePath);
        Assert.True(bytes is [0xEF, 0xBB, 0xBF, ..]);

        var root = JsonNode.Parse(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3))!;
        Assert.Equal("keep-me", (string?) root["installationId"]);
        var first = root["subscriptions"]![0]!;
        Assert.Equal("AzureCloud", (string?) first["environmentName"]);
        Assert.NotNull(first["managedByTenants"]);
        Assert.Contains("Zażółć", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Keeps_a_profile_without_byte_order_mark_without_one()
    {
        WriteProfile(bom: false);
        var store = new AzProfileStore(_dir);
        store.SetDefault(store.Load()[1]);

        Assert.False(File.ReadAllBytes(ProfilePath) is [0xEF, 0xBB, 0xBF, ..]);
    }

    [Fact]
    public void Switching_to_an_entry_no_longer_there_fails_and_changes_nothing()
    {
        WriteProfile();
        var store = new AzProfileStore(_dir);
        var before = File.ReadAllText(ProfilePath);

        var gone = new AzSub("33333333-0000-0000-0000-000000000000", "Gone", "Enabled", "carol@c.example", TenantA, false);
        Assert.Throws<InvalidOperationException>(() => store.SetDefault(gone));
        Assert.Equal(before, File.ReadAllText(ProfilePath));
    }
}

using System.Net.Http;
using System.IO;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using AzSwitch.Core;

namespace AzSwitch.Services;

public sealed record TenantDetails(string TenantId, string? DisplayName, string? DefaultDomain);

public static class AzCli
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string AzPath { get; } = FindAz();

    private static string FindAz()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "az.cmd");
                if (File.Exists(p)) return p;
            }
            catch (ArgumentException) { }
        }
        var def = @"C:\Program Files\Microsoft SDKs\Azure\CLI2\wbin\az.cmd";
        return File.Exists(def) ? def : "az.cmd";
    }

    public static async Task<(int Exit, string Out, string Err)> RunAsync(string args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(AzPath, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["AZURE_CORE_ONLY_SHOW_ERRORS"] = "true";
        psi.Environment["AZURE_CORE_NO_COLOR"] = "true";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start az.");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            return (-1, "", "Timed out waiting for az.");
        }
        return (p.ExitCode, await outTask, await errTask);
    }

    /// <summary>Gets an ARM token for the account that owns the given profile entry. Success = session is alive.</summary>
    public static async Task<(string? Token, string? Error)> GetTokenAsync(AzSub entry)
    {
        var (exit, stdout, stderr) = await RunAsync(
            $"account get-access-token --subscription {entry.Id} --query accessToken -o tsv", TimeSpan.FromSeconds(60));
        var token = stdout.Trim();
        if (exit == 0 && token.Length > 0) return (token, null);
        return (null, CleanError(stderr));
    }

    /// <summary>Lists tenants visible to the token's account (gives display names + default domains).</summary>
    public static async Task<List<TenantDetails>> GetTenantsAsync(string armToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/tenants?api-version=2022-12-01");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", armToken);
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var list = new List<TenantDetails>();
        foreach (var t in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            list.Add(new TenantDetails(
                t.GetProperty("tenantId").GetString() ?? "",
                t.TryGetProperty("displayName", out var dn) ? dn.GetString() : null,
                t.TryGetProperty("defaultDomain", out var dd) ? dd.GetString() : null));
        }
        return list;
    }

    /// <summary>Opens a visible console running `az ...`; completes when the window closes.</summary>
    public static Task RunInConsoleAsync(string args)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c \"\"{AzPath}\" {args} || pause\"") { UseShellExecute = true };
        var p = Process.Start(psi);
        return p is null ? Task.CompletedTask : p.WaitForExitAsync().ContinueWith(_ => p.Dispose());
    }

    private static string CleanError(string stderr)
    {
        var lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(l => l.Contains("AADSTS")) ?? lines.FirstOrDefault() ?? "Unknown error";
        if (line.StartsWith("ERROR:")) line = line[6..].Trim();
        return line.Length > 300 ? line[..300] + "…" : line;
    }
}

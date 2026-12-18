using Microsoft.Win32;

namespace AzSwitch.Services;

/// <summary>Starting with Windows: a value under the current user's Run key, so no administrator rights are needed.</summary>
internal static class Autostart {
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "AzSwitch";

    public static bool IsEnabled
    {
        get {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}

using System;
using Microsoft.Win32;

namespace Glint.Services;

/// <summary>Windows açılışında çalıştırma (HKCU\...\Run).</summary>
public static class StartupService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Glint";

    public static bool IsEnabled => Command != null;

    /// <summary>Kayıtlı başlatma komutu (tırnaklı exe yolu) veya yoksa null.</summary>
    public static string? Command
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }
}

using System;
using System.IO;
using System.Reflection;

namespace Glint.Services;

/// <summary>Kurulum bilgisi: Glint sabit klasörden mi (kurulu) yoksa derleme klasöründen mi (geliştirme) çalışıyor.</summary>
public static class AppInfo
{
    /// <summary>Yükleyicinin (Glint-Setup) ve install.ps1'in kurduğu yer.</summary>
    public static string InstallFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Glint");

    public static string ExePath => Environment.ProcessPath ?? "";

    public static bool IsInstalled =>
        ExePath.StartsWith(InstallFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    /// <summary>İki exe yolu aynı dosyayı mı gösteriyor (/ ve \ farkını yok sayar).</summary>
    public static bool SamePath(string? a, string? b) =>
        a != null && b != null
        && string.Equals(Path.GetFullPath(a.Replace('/', '\\')), Path.GetFullPath(b.Replace('/', '\\')), StringComparison.OrdinalIgnoreCase);
}

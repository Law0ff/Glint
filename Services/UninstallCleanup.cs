using System;

namespace Glint.Services;

/// <summary>
/// Kaldırıcının çağırdığı mod (<c>Glint.exe --uninstall</c>): bu kopyaya ait "Windows ile başlat" kaydını ve
/// Claude Code hook'unu temizler, yoksa Claude Code her oturumda silinmiş exe'yi çalıştırmaya çalışırdı.
/// Başka bir kopyayı (ör. geliştirme derlemesini) gösteren kayıtlara dokunmaz. Ayarlar (%AppData%\Glint) kalır.
/// </summary>
public static class UninstallCleanup
{
    public static int Run()
    {
        string exe = AppInfo.ExePath;
        try
        {
            if (AppInfo.SamePath(StartupService.Command?.Trim('"'), exe)) StartupService.SetEnabled(false);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        try
        {
            if (AppInfo.SamePath(ClaudeHookInstaller.InstalledCommand(), exe)) ClaudeHookInstaller.Uninstall();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        return 0;
    }
}

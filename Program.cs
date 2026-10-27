using System;
using Glint.Services;

namespace Glint;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Claude Code hook'u: arayüz yüklemeden olayı iletip hemen çık (WPF başlatmak gereksiz yavaşlık olurdu).
        if (args.Length > 0 && args[0] == "--hook")
            return HookRelay.Run(args);

        // Kaldırıcı: bu kopyaya ait başlangıç kaydını ve Claude Code hook'unu temizle
        if (args.Length > 0 && args[0] == "--uninstall")
            return UninstallCleanup.Run();

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

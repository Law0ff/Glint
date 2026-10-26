using System;
using TopDock.Services;

namespace TopDock;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Claude Code hook'u: arayüz yüklemeden olayı iletip hemen çık (WPF başlatmak gereksiz yavaşlık olurdu).
        if (args.Length > 0 && args[0] == "--hook")
            return HookRelay.Run(args);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

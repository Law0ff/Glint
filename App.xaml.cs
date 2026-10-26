using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TopDock.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TopDock;

public partial class App : Application
{
    Mutex? _mutex;
    bool _ownsMutex;
    Forms.NotifyIcon? _tray;
    MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "TopDock.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        base.OnStartup(e);

        // Kurulu kopya çalışıyorsa "Windows ile başlat" kaydını bu kopyaya yönlendir (eski geliştirme yolunu göstermesin)
        if (AppInfo.IsInstalled && StartupService.IsEnabled) StartupService.SetEnabled(true);

        bool demo = Array.IndexOf(e.Args, "--demo") >= 0;
        _window = new MainWindow { SkipIntro = demo };
        _window.Show();
        if (demo) RunLater(1, () => _window.RunDemo()); // tanıtım videosu senaryosu
        CreateTrayIcon();

        if (Array.IndexOf(e.Args, "--settings") >= 0) RunLater(1, ShowSettings);

        // Geliştirme: bildirim animasyonlarını gerçek mesaj beklemeden görmek için
        if (Array.IndexOf(e.Args, "--demo-slack") >= 0) RunLater(5, () => _window.DemoSlackNotification());
        if (Array.IndexOf(e.Args, "--demo-claude") >= 0) RunLater(5, () => _window.DemoClaudeNotification());
    }

    static void RunLater(double seconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    SettingsWindow? _settingsWindow;

    /// <summary>Ayarlar penceresini açar (zaten açıksa öne getirir).</summary>
    public void ShowSettings()
    {
        if (_window == null) return;
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(_window);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _window?.ReleaseReservedSpace(); // ekranın üstünden ayrılan yer geri verilsin
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        if (_ownsMutex) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    void CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        var settings = menu.Items.Add("Ayarlar…", null, (_, _) => ShowSettings());
        settings.Font = new Drawing.Font(settings.Font, Drawing.FontStyle.Bold);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Ayarlar klasörünü aç", null, (_, _) => OpenSettingsFolder());
        menu.Items.Add("Ayarları yeniden yükle", null, (_, _) => _window?.ReloadSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "TopDock",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) _window?.Peek();
        };
    }

    static void OpenSettingsFolder()
    {
        Directory.CreateDirectory(SettingsService.Folder);
        Process.Start(new ProcessStartInfo(SettingsService.Folder) { UseShellExecute = true });
    }

    // Tepsi ikonu: koyu bir kapsül ve yeşil nokta. Ayrı bir .ico dosyasına gerek kalmasın diye çizilir.
    static Drawing.Icon CreateIcon()
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            var rect = new Drawing.RectangleF(2, 9, 28, 14);
            float d = rect.Height;
            using var path = new Drawing.Drawing2D.GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 90, 180);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 180);
            path.CloseFigure();

            using var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 18, 18, 20));
            using var pen = new Drawing.Pen(Drawing.Color.FromArgb(235, 255, 255, 255), 2f);
            using var dot = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 50, 215, 75));
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            g.FillEllipse(dot, 20, 13, 6, 6);
        }
        return Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Dock sürekli açık kalan bir uygulama; tek bir hata yüzünden kapanmasın.
        Log(e.Exception);
        e.Handled = true;
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsService.Folder);
            File.AppendAllText(Path.Combine(SettingsService.Folder, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // loglama başarısızsa yapacak bir şey yok
        }
    }
}

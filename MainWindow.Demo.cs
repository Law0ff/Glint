using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TopDock.Interop;
using TopDock.Services;
using TopDock.Widgets;
using Windows.Media.Control;

namespace TopDock;

/// <summary>
/// Tanıtım videosu modu (TopDock.exe --demo): özellikleri sırayla oynatır.
/// Bildirim içerikleri uydurmadır (gerçek mesajlar/kişiler videoya girmesin); müzik, saat, hava durumu ve
/// Claude kullanımı gerçektir. Temiz bir arka plan için ekranın üstüne geçici olarak duvar kağıdı serilir.
/// </summary>
public partial class MainWindow
{
    bool _demoMode;

    /// <summary>Açılıştaki "merhaba" animasyonunu atla (demo kendi açılışını yapar).</summary>
    public bool SkipIntro { get; set; }

    public async void RunDemo()
    {
        _demoMode = true;
        var backdrop = CreateDemoBackdrop();
        List<GlobalSystemMediaTransportControlsSession>? pausedByDemo = null;

        try
        {
            await Task.Delay(400);
            WriteDemoMarker("demo-started"); // kayıt betiği bunu bekler: arka plan hazır
            await Task.Delay(1100);

            // 1) Spotify'dan müzik: kapsülde albüm kapağı ve equalizer belirir
            pausedByDemo = await _media.SoloPlayAsync("Spotify");
            if (pausedByDemo == null)
            {
                OpenPath("spotify:");
                await Task.Delay(7000);
                pausedByDemo = await _media.SoloPlayAsync("Spotify");
            }
            await Task.Delay(4500);

            // 2) Ses göstergesi (sistem sesine dokunmadan, sadece görüntü)
            for (float level = 0.40f; level <= 0.751f; level += 0.035f)
            {
                VolumeOsd.ShowVolume(level, false);
                ShowOsd();
                await Task.Delay(110);
            }
            await Task.Delay(2600);

            // 3) Slack ve WhatsApp mesajları
            Notify(DemoNotice("slack", "#oyun-tasarim", "Ece: Yeni bölüm tasarımları hazır, bakar mısın?",
                SlackWidget.SlackIcon, NotificationApp.Slack.Colors));
            await Task.Delay(6200);

            // 4) Claude Code işi bitirdi
            Notify(new IslandNotice("claude", "Claude bitti · Space Runner",
                "Seviye 12'deki çarpışma hatası düzeltildi, testler geçti.", null, ClaudeIcon, ClaudeColors, () => { }, IntPtr.Zero));
            await Task.Delay(6200);

            // 5) Commit ve push efekti
            Notify(new IslandNotice("git-commit", "Commit · Space Runner", "Fix collision on level 12",
                null, GitHubIcon, GitColors, () => { }, IntPtr.Zero));
            await Task.Delay(4600);
            Notify(new IslandNotice("git-push", "Push edildi · Space Runner/main", "3 commit gönderildi · son: Fix collision on level 12",
                null, GitHubIcon, GitColors, () => { }, IntPtr.Zero));
            await Task.Delay(6200);

            // 6) Takımdan GitHub'a yeni commit
            Notify(new IslandNotice("git-incoming", "Yeni commit · Space Runner/main", "Ece: Add new level art",
                null, GitHubIcon, GitIncomingColors, () => { }, IntPtr.Zero));
            await Task.Delay(6200);

            // 7) Kulaklık bağlandı
            Notify(new IslandNotice("audio", "JBL Go 3", "Ses buradan çıkıyor · pil %80",
                null, GlyphIcon("", Colors.White), AudioColors, () => { }, IntPtr.Zero));
            await Task.Delay(6200);

            // 8) Panel turu: Pomodoro çalışıyor, kartlar ve sağda ses kapsülü
            SlackCard.DemoMessage = new AppNotification(NotificationApp.Slack, "demo", "#oyun-tasarim",
                "Ece: Yeni bölüm tasarımları hazır, bakar mısın?", "Studio", DateTime.Now.AddMinutes(-1), null, null, 0, false);
            _pomodoro.Start();
            Expand(peekSeconds: 9);
            await Task.Delay(9600);
            Collapse();
            await Task.Delay(1500);
            _pomodoro.Reset(); // odak modu kapansın, yoksa kapanıştaki mesaj susturulur
            await Task.Delay(700);

            // 9) Kapanış: WhatsApp mesajı, balon kapanınca kapsülde yeşil "okunmamış" halka kalır
            Notify(DemoNotice("whatsapp", "Ahmet", "Akşam maça geliyor musun?",
                GlyphIcon("", NotificationApp.WhatsApp.Colors[0]), NotificationApp.WhatsApp.Colors));
            await Task.Delay(8000);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            WriteDemoMarker("demo-finished"); // kayıt, arka plan kalkmadan durdurulsun
            await Task.Delay(400);
            _missedDuringFocus.Clear(); // demo bildirimleri odak özeti olarak sonradan çıkmasın
            _pomodoro.Reset();
            SlackCard.DemoMessage = null;
            ClearUnread();
            backdrop.Close();
            if (pausedByDemo != null) await _media.RestoreAfterSoloAsync("Spotify", pausedByDemo);
            _demoMode = false;
        }
    }

    static void WriteDemoMarker(string name)
    {
        try { File.WriteAllText(Path.Combine(SettingsService.Folder, name), DateTime.Now.ToString("O")); }
        catch { }
    }

    static IslandNotice DemoNotice(string appId, string title, string body, ImageSource? icon, Color[] colors) =>
        new(appId, title, body, null, icon, colors, () => { }, IntPtr.Zero);

    /// <summary>Kaydın arkası temiz görünsün: ekranın üst şeridine duvar kağıdını serer (kapsülün altında kalır).</summary>
    Window CreateDemoBackdrop()
    {
        var bounds = TargetScreen().Bounds;
        double scale = Native.ScaleAt(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);

        var content = new Grid { Background = Brushes.Black };
        if (LoadWallpaper() is { } wallpaper)
            content.Children.Add(new Image { Source = wallpaper, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top });
        content.Children.Add(new Border
        {
            // Üst kısım hafif koyu: siyah kapsül duvar kağıdından ayrışsın
            Background = new LinearGradientBrush(Color.FromArgb(0x66, 0, 0, 0), Color.FromArgb(0x00, 0, 0, 0), 90),
        });

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = bounds.Left / scale,
            Top = bounds.Top / scale,
            Width = bounds.Width / scale,
            Height = 780, // tam ekran sayılmasın diye ekranın tamamını kaplamaz
            Content = content,
        };
        window.Show();
        PositionWindow(); // ada, arka planın üstünde kalsın
        return window;
    }

    static ImageSource? LoadWallpaper()
    {
        var candidates = new List<string?>
        {
            Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper"),
        };
        foreach (var path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                // sonraki adayı dene
            }
        }
        return null;
    }
}

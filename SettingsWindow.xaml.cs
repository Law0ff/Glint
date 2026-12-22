using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glint.Interop;
using Glint.Models;
using Glint.Services;

namespace Glint;

/// <summary>Tüm ayarlar; her değişiklik anında uygulanır ve kaydedilir.</summary>
public partial class SettingsWindow : Window
{
    readonly MainWindow _main;
    readonly AppSettings _settings;
    readonly DispatcherTimer _saveDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    bool _loading = true;

    public SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        _settings = main.Settings;
        _saveDelay.Tick += (_, _) =>
        {
            _saveDelay.Stop();
            SettingsService.Save(_settings);
        };

        BuildAppToggles();
        BuildScreenButtons();
        LoadValues();
        _loading = false;

        SourceInitialized += (_, _) =>
        {
            // Windows'un koyu başlık çubuğu
            int dark = 1;
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        };
        Closed += (_, _) =>
        {
            if (_saveDelay.IsEnabled) SettingsService.Save(_settings);
        };
    }

    void BuildAppToggles()
    {
        // Teşhis: uygulamanın bildirimleri Windows'a ulaşıyor mu? (Glint onları oradan okur)
        Dictionary<string, DateTime> latest;
        try { latest = NotificationWatcher.LatestArrivals(); }
        catch (Exception ex) { App.Log(ex); latest = new(); }

        foreach (var app in NotificationApp.All)
        {
            var label = new StackPanel();
            label.Children.Add(new TextBlock { Text = app.Name });
            label.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Hint"),
                Text = latest.TryGetValue(app.Id, out var at)
                    ? "Son bildirim: " + Ago(at)
                    : "Windows bildirim merkezinde bildirimi yok",
            });
            AppToggles.Children.Add(new CheckBox
            {
                Style = (Style)FindResource("ToggleSwitch"),
                Tag = "n:" + app.Id,
                Content = label,
            });
        }
        foreach (CheckBox box in AppToggles.Children) box.Click += Toggle_Click;
    }

    static string Ago(DateTime time)
    {
        var ago = DateTime.Now - time;
        if (ago < TimeSpan.FromMinutes(1)) return "şimdi";
        if (ago < TimeSpan.FromHours(1)) return $"{(int)ago.TotalMinutes} dk önce";
        if (ago < TimeSpan.FromDays(1)) return $"{(int)ago.TotalHours} sa önce";
        return $"{(int)ago.TotalDays} gün önce";
    }

    public void RefreshValues()
    {
        _loading = true;
        LoadValues();
        _loading = false;
    }

    void LoadValues()
    {
        OpacitySlider.Value = Math.Round((1 - _settings.IslandOpacity) * 100);
        UpdateOpacityLabel();
        CityBox.Text = _settings.WeatherCity ?? "";
        FocusBox.Text = _settings.FocusMinutes.ToString();
        BreakBox.Text = _settings.BreakMinutes.ToString();
        WeightBox.Text = _settings.BodyWeightKg?.ToString(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) ?? "";
        UpdateWaterInfo(_settings.BodyWeightKg);

        foreach (var box in FindToggles(this))
        {
            if (box.Tag is not string key) continue;
            box.IsChecked = key switch
            {
                _ when key.StartsWith("w:") => !_settings.HiddenWidgets.Contains(key[2..]),
                _ when key.StartsWith("n:") => _settings.NotificationApps.Contains(key[2..]),
                "weather" => _settings.ShowWeather,
                "notify-text" => _settings.ShowNotificationText,
                "claude-notify" => _settings.ClaudeNotifications,
                "fullscreen" => _settings.HideInFullscreen,
                "volume-osd" => _settings.VolumeOsd,
                "wheel" => _settings.WheelVolume,
                "startup" => StartupService.IsEnabled,
                "click-through" => _settings.ClickThroughPill,
                "reserve" => _settings.ReserveSpace,
                "audio-device" => _settings.AudioDeviceNotifications,
                "shelf-screenshots" => _settings.ShelfScreenshots,
                "focus-mute" => _settings.FocusMuteNotifications,
                "git-effects" => _settings.GitEffects,
                "git-incoming" => _settings.GitIncoming,
                "water" => _settings.WaterReminders,
                "stay-active" => _settings.StayActive,
                _ => box.IsChecked,
            };
        }
        ActiveRepoText.Text = _main.ActiveRepoSummary() is { } repo
            ? $"Şu an çalıştığın repo: {repo}"
            : "Son 2 saatte işlem yapılan bir repo bulunamadı (OneDrive\\Documents\\GitHub, source\\repos ve Claude oturumlarının klasörleri izleniyor)";
        UpdateHookStatus();
        UpdateScreenButtons();

        string folder = Path.GetDirectoryName(AppInfo.ExePath) ?? "";
        InstallInfo.Text = AppInfo.IsInstalled
            ? $"Sürüm {AppInfo.Version} · kurulu: {folder}"
            : $"Sürüm {AppInfo.Version} · geliştirme kopyası ({folder}). Kalıcı kurulum için proje klasöründeki install.ps1 çalıştırılır.";
    }

    void BuildScreenButtons()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            var button = new Button
            {
                Style = (Style)FindResource("DarkButton"),
                Margin = new Thickness(0, 0, 8, 6),
                Tag = screen.DeviceName,
                Content = $"Ekran {i + 1}{(screen.Primary ? " (ana)" : "")} · {screen.Bounds.Width}×{screen.Bounds.Height}",
            };
            button.Click += (_, _) =>
            {
                _settings.ScreenDeviceName = screen.Primary ? null : screen.DeviceName;
                UpdateScreenButtons();
                Commit();
            };
            ScreenButtons.Children.Add(button);
        }
    }

    void UpdateScreenButtons()
    {
        var primary = System.Windows.Forms.Screen.PrimaryScreen?.DeviceName;
        string selected = _settings.ScreenDeviceName ?? primary ?? "";
        // Seçili ekran takılı değilse ana ekranı işaretle
        if (System.Windows.Forms.Screen.AllScreens.All(s => s.DeviceName != selected)) selected = primary ?? "";

        foreach (Button button in ScreenButtons.Children)
        {
            button.Background = (string)button.Tag == selected
                ? new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF))
                : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C));
        }
    }

    // Mantıksal ağaç pencere çizilmeden de hazırdır (görsel ağaçtan farklı olarak).
    static IEnumerable<CheckBox> FindToggles(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is CheckBox box) yield return box;
            foreach (var nested in FindToggles(child)) yield return nested;
        }
    }

    void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not CheckBox box || box.Tag is not string key) return;
        bool on = box.IsChecked == true;

        if (key.StartsWith("w:")) SetMembership(_settings.HiddenWidgets, key[2..], !on);
        else if (key.StartsWith("n:")) SetMembership(_settings.NotificationApps, key[2..], on);
        else
        {
            switch (key)
            {
                case "weather": _settings.ShowWeather = on; break;
                case "notify-text": _settings.ShowNotificationText = on; break;
                case "claude-notify": _settings.ClaudeNotifications = on; break;
                case "fullscreen": _settings.HideInFullscreen = on; break;
                case "volume-osd": _settings.VolumeOsd = on; break;
                case "wheel": _settings.WheelVolume = on; break;
                case "click-through": _settings.ClickThroughPill = on; break;
                case "reserve": _settings.ReserveSpace = on; break;
                case "audio-device": _settings.AudioDeviceNotifications = on; break;
                case "shelf-screenshots": _settings.ShelfScreenshots = on; break;
                case "focus-mute": _settings.FocusMuteNotifications = on; break;
                case "git-effects": _settings.GitEffects = on; break;
                case "git-incoming": _settings.GitIncoming = on; break;
                case "water": _settings.WaterReminders = on; break;
                case "stay-active": _settings.StayActive = on; break;
                case "startup": StartupService.SetEnabled(on); return;
            }
        }
        Commit();
    }

    static void SetMembership(List<string> list, string id, bool include)
    {
        list.Remove(id);
        if (include) list.Add(id);
    }

    void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValue == null) return; // InitializeComponent sırasında
        UpdateOpacityLabel();
        if (_loading) return;
        _settings.IslandOpacity = 1 - Math.Round(OpacitySlider.Value) / 100.0;
        Commit();
    }

    void UpdateOpacityLabel() =>
        OpacityValue.Text = OpacitySlider.Value < 1 ? "opak" : $"%{Math.Round(OpacitySlider.Value)}";

    void CityBox_Commit(object sender, RoutedEventArgs e)
    {
        string city = CityBox.Text.Trim();
        string? value = city.Length == 0 ? null : city;
        if (value == _settings.WeatherCity) return;
        _settings.WeatherCity = value;
        Commit();
    }

    void PomodoroBox_Commit(object sender, RoutedEventArgs e)
    {
        int focus = int.TryParse(FocusBox.Text, out int f) ? Math.Clamp(f, 1, 180) : _settings.FocusMinutes;
        int rest = int.TryParse(BreakBox.Text, out int b) ? Math.Clamp(b, 1, 60) : _settings.BreakMinutes;
        FocusBox.Text = focus.ToString();
        BreakBox.Text = rest.ToString();
        if (focus == _settings.FocusMinutes && rest == _settings.BreakMinutes) return;
        _settings.FocusMinutes = focus;
        _settings.BreakMinutes = rest;
        Commit();
    }

    void WeightBox_Commit(object sender, RoutedEventArgs e)
    {
        string text = WeightBox.Text.Trim().Replace(',', '.');
        double? weight = double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double kg) && kg is > 20 and < 300
            ? Math.Round(kg, 1) : null;
        WeightBox.Text = weight?.ToString(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) ?? "";
        UpdateWaterInfo(weight);
        if (weight == _settings.BodyWeightKg) return;
        _settings.BodyWeightKg = weight;
        Commit();
    }

    /// <summary>Kiloya göre günlük hedef ve hatırlatma aralığı (kilo × 33 ml).</summary>
    void UpdateWaterInfo(double? weight)
    {
        int goal = WaterReminder.DailyGoalMl(weight);
        int glasses = WaterReminder.GlassesFor(goal);
        var culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        WaterInfo.Text = $"Günlük hedef {(goal / 1000.0).ToString("0.0", culture)} L · {glasses} bardak (250 ml) · " +
                         $"~{(int)WaterReminder.IntervalFor(glasses).TotalMinutes} dk'da bir" +
                         (weight == null ? " (kilo girilmedi, 70 kg varsayıldı)" : "");
    }

    void TextBox_EnterCommits(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Keyboard.ClearFocus(); // LostFocus kaydeder
    }

    void Commit()
    {
        _main.ApplySettings();
        _saveDelay.Stop();
        _saveDelay.Start();
    }

    /// <summary>Hook kurulu ve bu kopyayı gösteriyor mu? (Başka bir konumu gösteriyorsa güncellenmeli.)</summary>
    static bool HookPointsHere() =>
        ClaudeHookInstaller.IsInstalled() && AppInfo.SamePath(ClaudeHookInstaller.InstalledCommand(), AppInfo.ExePath);

    void UpdateHookStatus()
    {
        bool installed = ClaudeHookInstaller.IsInstalled();
        if (!installed)
        {
            HookStatus.Text = "Claude Code'a bağlı değil";
            HookButton.Content = "Bağla";
        }
        else if (HookPointsHere())
        {
            HookStatus.Text = "Claude Code'a bağlı (~/.claude/settings.json içinde hook var)";
            HookButton.Content = "Bağlantıyı kaldır";
        }
        else
        {
            HookStatus.Text = $"Bağlantı başka bir kopyayı gösteriyor: {ClaudeHookInstaller.InstalledCommand()}";
            HookButton.Content = "Bu kopyaya bağla";
        }
    }

    void HookButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (HookPointsHere()) ClaudeHookInstaller.Uninstall();
            else ClaudeHookInstaller.Install(); // yoksa ekler, eski konumu gösteriyorsa günceller
            UpdateHookStatus();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            HookStatus.Text = "Claude Code ayarları değiştirilemedi: " + ex.Message;
        }
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsService.Folder);
        Process.Start(new ProcessStartInfo(SettingsService.Folder) { UseShellExecute = true });
    }
}

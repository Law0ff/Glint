using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TopDock.Services;

namespace TopDock.Widgets;

/// <summary>5 saatlik + haftalık limit kartı. Claude ve ChatGPT için aynı kart, farklı kaynak/renk/logo.</summary>
public partial class UsageLimitWidget : UserControl
{
    static readonly CultureInfo Turkish = new("tr-TR");
    IUsageSource? _source;
    Brush _accent = Brushes.White;

    public UsageLimitWidget()
    {
        InitializeComponent();
        // Karta tıklayınca hemen yenile
        MouseLeftButtonUp += (_, _) => _source?.Refresh(TimeSpan.FromSeconds(5));
    }

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public Geometry? Logo
    {
        get => LogoPath.Data;
        set => LogoPath.Data = value;
    }

    public Brush Accent
    {
        get => _accent;
        set
        {
            _accent = value;
            LogoPath.Stroke = value;
            Render();
        }
    }

    public void Attach(IUsageSource source)
    {
        _source = source;
        source.Changed += Render;
        Render();
    }

    /// <summary>Kalan süre yazıları dakikada bir değiştiği için saat tikinde de çağrılır.</summary>
    public void Render()
    {
        if (_source == null) return;

        bool hasData = _source.Session != null || _source.Weekly != null;
        BarsPanel.Visibility = hasData ? Visibility.Visible : Visibility.Collapsed;
        HintText.Visibility = hasData ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = _source.Error ?? "Yükleniyor…";

        // Veri varken hata = eski veri gösteriliyor; başlıkta vurgulu yaz.
        StatusText.Text = hasData && _source.Error != null ? _source.Error : _source.Plan ?? "";
        StatusText.Foreground = hasData && _source.Error != null ? _accent : (Brush)FindResource("SubtleTextBrush");

        RenderWindow(_source.Session, SessionText, SessionLabel, SessionFill, SessionTrack, "5 saat", FormatSessionReset);
        RenderWindow(_source.Weekly, WeeklyText, WeeklyLabel, WeeklyFill, WeeklyTrack, "Haftalık", FormatWeeklyReset);
    }

    void RenderWindow(UsageWindow? window, TextBlock percentText, TextBlock label, Border fill, FrameworkElement track,
        string name, Func<DateTimeOffset, string> formatReset)
    {
        if (window == null)
        {
            percentText.Text = "–";
            label.Text = name;
            fill.Width = 0;
            return;
        }

        percentText.Text = $"{window.Percent:0}%";
        label.Text = window.ResetsAt is { } resets ? $"{name} · {formatReset(resets)}" : name;
        fill.Background = window.Percent >= 90 ? (Brush)FindResource("DangerBrush") : _accent;

        double target = Math.Max(0, track.ActualWidth * Math.Clamp(window.Percent / 100.0, 0, 1));
        fill.BeginAnimation(WidthProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    static string FormatSessionReset(DateTimeOffset resetsAt)
    {
        var left = resetsAt - DateTimeOffset.Now;
        if (left <= TimeSpan.Zero) return "sıfırlandı";
        return left.TotalHours >= 1
            ? $"{(int)left.TotalHours} sa {left.Minutes} dk"
            : $"{Math.Max(1, left.Minutes)} dk";
    }

    static string FormatWeeklyReset(DateTimeOffset resetsAt)
    {
        var local = resetsAt.LocalDateTime;
        var today = DateTime.Today;
        string day = local.Date == today ? "bugün"
            : local.Date == today.AddDays(1) ? "yarın"
            : local.ToString("ddd", Turkish);
        return $"{day} {local:HH:mm}";
    }
}

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glint.Services;

namespace Glint.Widgets;

/// <summary>Günün su takibi: içilen / hedef, ilerleme ve sıradaki hatırlatma; +/− ile bardak eklenir.</summary>
public partial class WaterWidget : UserControl
{
    static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    WaterReminder? _water;

    public WaterWidget()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => Render(); // panel açılınca güncel hale gelsin
        Track.SizeChanged += (_, _) => Render();
    }

    public void Attach(WaterReminder water)
    {
        _water = water;
        water.Changed += Render;
        Render();
    }

    /// <summary>Panel açıkken saat tikinde de çağrılır ("Sonraki 14:15" güncel kalsın).</summary>
    public void Render()
    {
        if (_water == null || !IsVisible) return;

        int glasses = _water.Glasses, target = _water.TargetGlasses;
        AmountText.Text = Liters(_water.DrunkMl);
        GoalText.Text = $"/ {Liters(_water.GoalMl)} L";
        CountText.Text = $"{glasses}/{target} bardak";
        Fill.Width = Track.ActualWidth * Math.Clamp(glasses / (double)target, 0, 1);

        bool on = _water.Enabled;
        BellButton.Content = on ? "" : ""; // zil / üstü çizili zil
        BellButton.Foreground = (Brush)FindResource(on ? "SubtleTextBrush" : "RecordBrush");
        BellButton.ToolTip = on ? "Su hatırlatmalarını kapat" : "Su hatırlatmalarını aç";

        var now = DateTime.Now;
        var next = _water.NextReminder(now);
        NextText.Text = glasses >= target ? "Hedef tamam"
            : !_water.Enabled ? "Hatırlatma kapalı"
            : next.Date == now.Date ? $"Sonraki {next:HH\\:mm}" : "Yarın 09:00";
    }

    static string Liters(int ml) => (ml / 1000.0).ToString("0.0", Turkish);

    /// <summary>Zil düğmesiyle hatırlatmalar açıldı/kapandı (açık ayarlar penceresi güncellensin).</summary>
    public event Action<bool>? RemindersToggled;

    void Bell_Click(object sender, RoutedEventArgs e)
    {
        if (_water == null) return;
        _water.SetEnabled(!_water.Enabled);
        RemindersToggled?.Invoke(_water.Enabled);
    }

    void Add_Click(object sender, RoutedEventArgs e) => _water?.AddGlass(1);
    void Remove_Click(object sender, RoutedEventArgs e) => _water?.AddGlass(-1);
}

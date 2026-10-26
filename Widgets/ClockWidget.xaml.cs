using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TopDock.Services;

namespace TopDock.Widgets;

public partial class ClockWidget : UserControl
{
    static readonly CultureInfo Turkish = new("tr-TR");
    static readonly Brush SunBrush = Frozen(Color.FromRgb(0xFF, 0xD6, 0x0A));
    static readonly Brush RainBrush = Frozen(Color.FromRgb(0x64, 0xD2, 0xFF));
    WeatherService? _weather;
    bool _showWeather = true;

    public ClockWidget() => InitializeComponent();

    public bool ShowWeather
    {
        get => _showWeather;
        set
        {
            _showWeather = value;
            RenderWeather();
        }
    }

    public void Update(DateTime now)
    {
        TimeText.Text = now.ToString("HH:mm");
        DateText.Text = now.ToString("d MMMM dddd", Turkish);
    }

    public void AttachWeather(WeatherService weather)
    {
        _weather = weather;
        weather.Changed += RenderWeather;
        RenderWeather();
    }

    void RenderWeather()
    {
        if (_weather == null) return;
        if (!_showWeather)
        {
            WeatherPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (_weather.Temperature is not { } temperature || _weather.Code is not { } code)
        {
            // Hiç veri yoksa hatayı küçük gri yaz; ilk yüklemede boş kalsın.
            WeatherPanel.Visibility = _weather.Error != null ? Visibility.Visible : Visibility.Collapsed;
            WeatherGlyph.Text = "";
            WeatherTemp.Text = "";
            WeatherText.Text = _weather.Error ?? "";
            return;
        }

        var (glyph, text) = WeatherService.Describe(code, _weather.IsDay);
        WeatherPanel.Visibility = Visibility.Visible;
        WeatherGlyph.Text = glyph;
        WeatherGlyph.Foreground = glyph is "☀" or "⛅" or "⛈" ? SunBrush
            : glyph is "🌧" ? RainBrush
            : (Brush)FindResource("TextBrush");
        WeatherTemp.Text = $"{Math.Round(temperature):0}°";
        WeatherText.Text = _weather.City ?? text;
    }

    static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

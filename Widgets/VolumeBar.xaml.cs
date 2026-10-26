using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TopDock.Services;

namespace TopDock.Widgets;

public partial class VolumeBar : UserControl
{
    AudioService? _audio;
    bool _dragging;

    public VolumeBar()
    {
        InitializeComponent();
        PreviewMouseWheel += (_, e) =>
        {
            _audio?.StepVolume(e.Delta / 120);
            e.Handled = true;
        };
        Track.SizeChanged += (_, _) => Render(animate: false);
    }

    /// <summary>Sürükleme sürerken ada kapanmasın diye ana pencere buna bakar.</summary>
    public bool IsDragging => _dragging;

    public void Attach(AudioService audio)
    {
        _audio = audio;
        Render(animate: false);
    }

    /// <summary>Ses başka yerden değişince (klavye, Windows menüsü) çağrılır.</summary>
    public void Render(bool animate = true)
    {
        if (_audio == null) return;

        float volume = _audio.Volume;
        bool muted = _audio.Muted;
        int percent = (int)Math.Round(volume * 100);

        PercentText.Text = muted ? "—" : percent.ToString();
        MuteButton.Content = muted || percent == 0 ? ""
            : percent < 34 ? ""
            : percent < 67 ? ""
            : "";
        Fill.Opacity = muted ? 0.35 : 1;

        double target = Track.ActualHeight * Math.Clamp(volume, 0, 1);
        if (animate && !_dragging)
        {
            Fill.BeginAnimation(HeightProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
        else
        {
            Fill.BeginAnimation(HeightProperty, null);
            Fill.Height = target;
        }
    }

    void Track_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        Track.CaptureMouse();
        SetFromPointer(e);
        e.Handled = true;
    }

    void Track_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging) SetFromPointer(e);
    }

    void Track_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        Track.ReleaseMouseCapture();
        e.Handled = true;
    }

    void Track_LostMouseCapture(object sender, MouseEventArgs e) => _dragging = false;

    /// <summary>Çubukta tıklanan yükseklik = ses seviyesi (alt %0, üst %100).</summary>
    void SetFromPointer(MouseEventArgs e)
    {
        if (_audio == null || Track.ActualHeight <= 0) return;
        double y = e.GetPosition(Track).Y;
        float level = (float)Math.Clamp(1 - y / Track.ActualHeight, 0, 1);

        // Hemen tepki versin; Windows'tan gelen bildirim de aynı değeri onaylar
        Fill.BeginAnimation(HeightProperty, null);
        Fill.Height = Track.ActualHeight * level;
        PercentText.Text = ((int)Math.Round(level * 100)).ToString();
        _audio.SetVolume(level);
    }

    void MuteButton_Click(object sender, RoutedEventArgs e) => _audio?.ToggleMute();
}

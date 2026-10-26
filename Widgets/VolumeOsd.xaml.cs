using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TopDock.Widgets;

public partial class VolumeOsd : UserControl
{
    const double FallbackBarWidth = 200;

    public VolumeOsd() => InitializeComponent();

    public void ShowVolume(float volume, bool muted)
    {
        BarPanel.Visibility = Visibility.Visible;
        LabelText.Visibility = Visibility.Collapsed;

        int percent = (int)Math.Round(volume * 100);
        Glyph.Text = muted || percent == 0 ? ""   // sessiz
            : percent < 34 ? ""
            : percent < 67 ? ""
            : "";
        Glyph.Foreground = (Brush)FindResource(muted ? "SubtleTextBrush" : "TextBrush");
        ValueText.Text = muted ? "" : percent.ToString();
        Fill.Opacity = muted ? 0.35 : 1;

        double width = BarPanel.ActualWidth > 0 ? BarPanel.ActualWidth : FallbackBarWidth;
        Fill.BeginAnimation(WidthProperty, new DoubleAnimation(width * Math.Clamp(volume, 0, 1), TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    public void ShowMic(bool muted)
    {
        BarPanel.Visibility = Visibility.Collapsed;
        LabelText.Visibility = Visibility.Visible;
        ValueText.Text = "";

        Glyph.Text = muted ? "" : "";
        Glyph.Foreground = (Brush)FindResource(muted ? "RecordBrush" : "TextBrush");
        LabelText.Text = muted ? "Mikrofon kapalı" : "Mikrofon açık";
    }
}

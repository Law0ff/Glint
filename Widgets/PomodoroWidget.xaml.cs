using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glint.Services;

namespace Glint.Widgets;

public partial class PomodoroWidget : UserControl
{
    const double RingSize = 72; // XAML'daki halka boyutu

    PomodoroTimer? _timer;

    public PomodoroWidget()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => Render(); // panel açılınca güncel hale gelsin
    }

    public void Attach(PomodoroTimer timer)
    {
        _timer = timer;
        timer.Tick += Render;
        Render();
    }

    void Render()
    {
        // Panel kapalıyken görünmez halkayı saniyede 4 kez yeniden çizmeye gerek yok
        if (_timer == null || !IsVisible) return;

        bool focus = _timer.Phase == PomodoroPhase.Focus;
        TimeText.Text = PomodoroTimer.Format(_timer.Remaining);
        PhaseText.Text = focus ? "Odak" : "Mola";
        ProgressRing.Stroke = (Brush)FindResource(focus ? "FocusBrush" : "BreakBrush");
        ToggleButton.Content = _timer.IsRunning ? "" : "";

        // Halka kalan süreyi gösterir. StrokeDashArray, çizgi kalınlığı cinsinden çalışır.
        double fraction = Math.Clamp(_timer.RemainingFraction, 0, 1);
        double thickness = ProgressRing.StrokeThickness;
        double circumference = Math.PI * (RingSize - thickness);
        ProgressRing.StrokeDashArray = new DoubleCollection { circumference * fraction / thickness, 1000 };
        ProgressRing.Visibility = fraction < 0.005 ? Visibility.Hidden : Visibility.Visible;
    }

    void Toggle_Click(object sender, RoutedEventArgs e) => _timer?.Toggle();
    void Reset_Click(object sender, RoutedEventArgs e) => _timer?.Reset();
}

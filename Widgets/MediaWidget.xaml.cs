using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using TopDock.Services;

namespace TopDock.Widgets;

public partial class MediaWidget : UserControl
{
    MediaService? _media;

    public MediaWidget() => InitializeComponent();

    public void Attach(MediaService media)
    {
        _media = media;
        media.Changed += Render;
        Render();
    }

    void Render()
    {
        if (_media == null) return;

        bool hasSession = _media.HasSession;
        PlayerPanel.Visibility = hasSession ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = hasSession ? Visibility.Collapsed : Visibility.Visible;

        TitleText.Text = string.IsNullOrWhiteSpace(_media.Title) ? "Bilinmeyen parça" : _media.Title;
        ArtistText.Text = _media.Artist ?? "";
        ArtBrush.ImageSource = _media.Thumbnail;
        PlayButton.Content = _media.IsPlaying ? "" : "";
        RenderProgress();
    }

    /// <summary>İlerleme çubuğu; panel açıkken saniyede bir çağrılır.</summary>
    public void RenderProgress()
    {
        if (_media == null) return;

        var duration = _media.Duration;
        bool hasTimeline = duration > TimeSpan.FromSeconds(1);
        ProgressRow.Visibility = hasTimeline ? Visibility.Visible : Visibility.Hidden;
        if (!hasTimeline) return;

        var position = _media.Position;
        ElapsedText.Text = Format(position);
        RemainingText.Text = "-" + Format(duration - position);
        SeekBar.Cursor = _media.CanSeek ? Cursors.Hand : Cursors.Arrow;

        double fraction = Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1);
        // Saniyede bir güncellendiği için 1 sn'lik doğrusal animasyon çubuğu akıcı ilerletir
        SeekFill.BeginAnimation(WidthProperty,
            new DoubleAnimation(SeekBar.ActualWidth * fraction, TimeSpan.FromMilliseconds(_media.IsPlaying ? 1000 : 150)));
    }

    void SeekBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_media == null || !_media.CanSeek || SeekBar.ActualWidth <= 0) return;
        double fraction = Math.Clamp(e.GetPosition(SeekBar).X / SeekBar.ActualWidth, 0, 1);
        _media.Seek(TimeSpan.FromSeconds(_media.Duration.TotalSeconds * fraction));
        RenderProgress();
        e.Handled = true;
    }

    static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    void Previous_Click(object sender, RoutedEventArgs e) => _media?.Previous();
    void PlayPause_Click(object sender, RoutedEventArgs e) => _media?.TogglePlayPause();
    void Next_Click(object sender, RoutedEventArgs e) => _media?.Next();
}

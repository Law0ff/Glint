using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using TopDock.Services;

namespace TopDock.Widgets;

public partial class SlackWidget : UserControl
{
    static readonly string SlackExe = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"slack\slack.exe");

    static ImageSource? _slackIcon;
    static bool _slackIconLoaded;

    /// <summary>Slack'in kendi ikonu (kurulu değilse null). Kart ve bildirim balonu paylaşır.</summary>
    internal static ImageSource? SlackIcon
    {
        get
        {
            if (!_slackIconLoaded)
            {
                _slackIconLoaded = true;
                _slackIcon = File.Exists(SlackExe) ? IconService.GetIcon(SlackExe, 64) : null;
            }
            return _slackIcon;
        }
    }

    NotificationWatcher? _notifications;
    string? _avatarPath;

    public SlackWidget()
    {
        InitializeComponent();

        BigSlackIcon.Source = SlackIcon;
        BadgeIcon.Source = SlackIcon;
        EmptyIcon.Source = SlackIcon;

        MouseLeftButtonUp += (_, _) => OpenLatest();
    }

    /// <summary>Slack açıldığında dışarıdan bildirilir (ör. adayı kapatmak için).</summary>
    public event Action? Opened;

    public void Attach(NotificationWatcher notifications)
    {
        _notifications = notifications;
        notifications.SlackChanged += Render;
        Render();
    }

    AppNotification? _demoMessage;

    /// <summary>Tanıtım videosu için gerçek mesaj yerine gösterilecek örnek mesaj (null = gerçek mesaj).</summary>
    public AppNotification? DemoMessage
    {
        get => _demoMessage;
        set
        {
            _demoMessage = value;
            Render();
        }
    }

    /// <summary>"x dk önce" yazısı için saat tikinde de çağrılır.</summary>
    public void Render()
    {
        var message = _demoMessage ?? _notifications?.LatestSlack;
        MessagePanel.Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = message != null ? Visibility.Collapsed : Visibility.Visible;
        if (message == null) return;

        TitleText.Text = message.Title;
        BodyText.Text = message.Body;
        TimeText.Text = FormatAgo(message.Arrived);
        WorkspaceText.Text = string.IsNullOrWhiteSpace(message.Header) ? "Slack" : $"Slack · {message.Header}";

        if (message.AvatarPath != _avatarPath)
        {
            _avatarPath = message.AvatarPath;
            AvatarBrush.ImageSource = LoadImage(message.AvatarPath);
        }
        bool hasAvatar = AvatarBrush.ImageSource != null;
        BigSlackIcon.Visibility = hasAvatar ? Visibility.Collapsed : Visibility.Visible;
        BadgeIcon.Visibility = hasAvatar ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Kartın kenarlığını Slack renginde birkaç kez yakıp söndürür.</summary>
    public void Flash()
    {
        var brush = new SolidColorBrush(Colors.Transparent);
        CardBorder.BorderBrush = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation((Color)FindResource("SlackPink"), TimeSpan.FromMilliseconds(320))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    /// <summary>Son mesajın konuşmasını (yoksa Slack'i) açar.</summary>
    public void OpenLatest()
    {
        try
        {
            string target = _notifications?.LatestSlack?.LaunchUri ?? (File.Exists(SlackExe) ? SlackExe : "slack://open");
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            Opened?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    internal static ImageSource? LoadImage(string? path)
    {
        if (path == null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    static string FormatAgo(DateTime time)
    {
        var ago = DateTime.Now - time;
        if (ago < TimeSpan.FromMinutes(1)) return "şimdi";
        if (ago < TimeSpan.FromHours(1)) return $"{(int)ago.TotalMinutes} dk önce";
        if (ago < TimeSpan.FromDays(1)) return $"{(int)ago.TotalHours} sa önce";
        return time.ToString("d MMM", new System.Globalization.CultureInfo("tr-TR"));
    }
}

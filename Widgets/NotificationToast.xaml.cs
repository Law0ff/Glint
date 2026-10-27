using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Glint.Widgets;

public partial class NotificationToast : UserControl
{
    // Su yüzeyinin bardaktaki yeri (TranslateTransform.Y): boşa yakın / dolu
    const double LowWater = 20, FullWater = 0;

    public NotificationToast() => InitializeComponent();

    /// <summary>Bardağa tıklandı ("içtim"). Bardak dolma animasyonu kendiliğinden oynar.</summary>
    public event Action? GlassClicked;

    /// <param name="avatar">Gönderenin resmi (varsa büyük gösterilir, uygulama ikonu köşeye rozet olur).</param>
    /// <param name="icon">Uygulamanın ikonu.</param>
    /// <param name="glass">Su hatırlatması: "şimdi" yerine tıklanabilir bardak.</param>
    public void Show(string title, string body, ImageSource? avatar, ImageSource? icon, bool glass = false)
    {
        TitleText.Text = title;
        BodyText.Text = body;
        BodyText.Visibility = string.IsNullOrWhiteSpace(body) ? Visibility.Collapsed : Visibility.Visible;

        AvatarBrush.ImageSource = avatar;
        BigIcon.Source = icon;
        BadgeIcon.Source = icon;
        bool hasAvatar = avatar != null;
        BigIcon.Visibility = hasAvatar ? Visibility.Collapsed : Visibility.Visible;
        BadgeIcon.Visibility = hasAvatar && icon != null ? Visibility.Visible : Visibility.Collapsed;

        GlassButton.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
        TimeText.Visibility = glass ? Visibility.Collapsed : Visibility.Visible;
        GlassButton.IsEnabled = true;
        if (glass) StartWaves();
        else StopWaves();
    }

    /// <summary>Balon kapanırken: görünmeyen dalga animasyonu çizim yaptırmasın.</summary>
    public void StopWaves()
    {
        WaterOffset.BeginAnimation(TranslateTransform.XProperty, null);
        WaterOffset.BeginAnimation(TranslateTransform.YProperty, null);
        WaterOffset.Y = LowWater;
    }

    void StartWaves()
    {
        WaterOffset.BeginAnimation(TranslateTransform.YProperty, null);
        WaterOffset.Y = LowWater;
        // Dalga deseni 11 birimde bir tekrar eder: kaydırınca su yüzeyi sürekli dalgalanır
        var wave = new DoubleAnimation(0, -11, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
        WaterOffset.BeginAnimation(TranslateTransform.XProperty, wave);
    }

    void Glass_Click(object sender, RoutedEventArgs e)
    {
        GlassButton.IsEnabled = false; // çift tıklama iki bardak saymasın
        WaterOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(FullWater, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        GlassClicked?.Invoke();
    }
}

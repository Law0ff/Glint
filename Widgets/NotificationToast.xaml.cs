using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TopDock.Widgets;

public partial class NotificationToast : UserControl
{
    public NotificationToast() => InitializeComponent();

    /// <param name="avatar">Gönderenin resmi (varsa büyük gösterilir, uygulama ikonu köşeye rozet olur).</param>
    /// <param name="icon">Uygulamanın ikonu.</param>
    public void Show(string title, string body, ImageSource? avatar, ImageSource? icon)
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
    }
}

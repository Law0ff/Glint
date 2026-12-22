using System.Collections.Generic;

namespace Glint.Models;

public sealed class AppSettings
{
    public List<DockItem> Items { get; set; } = new();
    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>Kapalı haldeki kapsülün opaklığı: 1 = tam siyah, düşük değer = daha saydam. Açılınca her zaman siyahtır.</summary>
    public double IslandOpacity { get; set; } = 0.7;

    /// <summary>Hava durumu için şehir. Boşsa Windows konum servisi kullanılır.</summary>
    public string? WeatherCity { get; set; }

    public bool ShowWeather { get; set; } = true;

    /// <summary>Panelde gizlenen kartlar: claude, chatgpt, pomodoro, media, slack, note.</summary>
    public List<string> HiddenWidgets { get; set; } = new();

    /// <summary>Bildirimi balon olarak gösterilecek uygulamalar (NotificationApp.Id).</summary>
    public List<string> NotificationApps { get; set; } = new() { "slack", "whatsapp", "discord", "teams", "telegram", "mail" };

    /// <summary>Bildirim balonunda mesaj gösterilsin mi. Kapalıyken balon açılmaz; kapsül sadece uygulamanın renklerinde parlar.</summary>
    public bool ShowNotificationText { get; set; } = true;

    /// <summary>Claude Code hook olaylarını (bitti / onay bekliyor) balon olarak göster.</summary>
    public bool ClaudeNotifications { get; set; } = true;

    /// <summary>Ses çıkışı değişince (kulaklık bağlanınca) cihaz adını ve pilini göster.</summary>
    public bool AudioDeviceNotifications { get; set; } = true;

    /// <summary>Pomodoro odak süresince uygulama bildirimlerini sustur; bitince özet göster.</summary>
    public bool FocusMuteNotifications { get; set; } = true;

    /// <summary>Ses değişince kapsül ses çubuğuna dönüşsün.</summary>
    public bool VolumeOsd { get; set; } = true;

    /// <summary>Kapalı kapsülün üzerinde fare tekerleğiyle ses ayarı.</summary>
    public bool WheelVolume { get; set; } = true;

    /// <summary>Raftaki dosyalar (yolları).</summary>
    public List<string> ShelfItems { get; set; } = new();

    /// <summary>Yeni ekran görüntülerini rafa al ve kapsülde göster.</summary>
    public bool ShelfScreenshots { get; set; } = true;

    /// <summary>Kapsülün durduğu ekran (Screen.DeviceName). Boşsa ana ekran.</summary>
    public string? ScreenDeviceName { get; set; }

    /// <summary>
    /// Kapalı kapsül tıklamaları engellemesin (altındaki tarayıcı sekmesine tıklanabilir); kapsül fare üzerinde
    /// bir an durunca açılır.
    /// </summary>
    public bool ClickThroughPill { get; set; } = true;

    /// <summary>Ekranın üstünden kapsül kadar yer ayır (büyütülmüş pencereler altında başlar).</summary>
    public bool ReserveSpace { get; set; }

    /// <summary>Commit ve push yapınca kapsülde efekt (tüm repolar).</summary>
    public bool GitEffects { get; set; } = true;

    /// <summary>Çalışılan repoya GitHub'dan yeni commit gelince haber ver.</summary>
    public bool GitIncoming { get; set; } = true;

    /// <summary>Çevrimiçi kal: Slack/Teams/Discord "uzakta"ya düşmesin (boştayken görünmez tuş, uyku engeli).</summary>
    public bool StayActive { get; set; }

    /// <summary>Su içme hatırlatıcısı (09:00–18:00 arası).</summary>
    public bool WaterReminders { get; set; } = true;

    /// <summary>Günlük su ihtiyacı için kilo (kg). Boşsa 70 kg varsayılır.</summary>
    public double? BodyWeightKg { get; set; }

    /// <summary>WaterDay günü içilen bardak sayısı ve en son gösterilen hatırlatma (gün değişince sıfırlanır).</summary>
    public string? WaterDay { get; set; }
    public int WaterGlasses { get; set; }
    public int WaterLastSlot { get; set; } = -1;
}

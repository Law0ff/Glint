using System;
using System.Linq;
using System.Windows.Media;

namespace TopDock.Services;

/// <summary>
/// Bildirimi balon olarak gösterilebilen bir uygulama: Windows bildirim kaydındaki uygulama kimliğinden
/// (masaüstü uygulaması) veya tarayıcı bildiriminin içindeki site adresinden (web sürümü) tanınır.
/// </summary>
public sealed class NotificationApp
{
    static readonly string[] BrowserKeys = { "chrome", "msedge", "edge", "firefox", "brave", "opera", "vivaldi" };

    readonly string[] _handlerKeys;
    readonly string[] _webHosts;

    NotificationApp(string id, string name, string[] colors, string[] handlerKeys, string[] webHosts, string? webUrl)
    {
        Id = id;
        Name = name;
        Colors = colors.Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray();
        _handlerKeys = handlerKeys;
        _webHosts = webHosts;
        WebUrl = webUrl;
    }

    public string Id { get; }
    public string Name { get; }

    /// <summary>Halkanın döndüğü marka renkleri.</summary>
    public Color[] Colors { get; }

    /// <summary>Web sürümünden gelen bildirime tıklanınca açılacak adres.</summary>
    public string? WebUrl { get; }

    public static readonly NotificationApp Slack = new("slack", "Slack",
        new[] { "#36C5F0", "#2EB67D", "#ECB22E", "#E01E5A" }, new[] { "slack" }, new[] { "app.slack.com" }, "https://app.slack.com");

    public static readonly NotificationApp WhatsApp = new("whatsapp", "WhatsApp",
        new[] { "#25D366", "#128C7E", "#34B7F1" }, new[] { "whatsapp" }, new[] { "web.whatsapp.com" }, "https://web.whatsapp.com");

    public static readonly NotificationApp Discord = new("discord", "Discord",
        new[] { "#5865F2", "#EB459E", "#7289DA" }, new[] { "discord" }, new[] { "discord.com" }, "https://discord.com/app");

    public static readonly NotificationApp Teams = new("teams", "Microsoft Teams",
        new[] { "#7B83EB", "#5059C9", "#464EB8" }, new[] { "teams" }, new[] { "teams.microsoft.com", "teams.live.com" }, "https://teams.microsoft.com");

    public static readonly NotificationApp Telegram = new("telegram", "Telegram",
        new[] { "#2AABEE", "#229ED9", "#7FD1FF" }, new[] { "telegram" }, new[] { "web.telegram.org" }, "https://web.telegram.org");

    public static readonly NotificationApp Mail = new("mail", "Mail (Outlook / Gmail)",
        new[] { "#0078D4", "#28A8EA", "#50D9FF" }, new[] { "outlook", "windowscommunicationsapps" },
        new[] { "mail.google.com", "outlook.live.com", "outlook.office.com" }, null);

    public static readonly NotificationApp[] All = { Slack, WhatsApp, Discord, Teams, Telegram, Mail };

    /// <summary>Bildirimin hangi uygulamaya ait olduğunu bulur; tarayıcıdan geldiyse <paramref name="fromBrowser"/> true olur.</summary>
    public static NotificationApp? Classify(string handler, string payload, out bool fromBrowser)
    {
        fromBrowser = false;
        foreach (var app in All)
        {
            if (app._handlerKeys.Any(k => handler.Contains(k, StringComparison.OrdinalIgnoreCase))) return app;
        }

        // Web sürümleri: tarayıcı bildirimleri sitenin adresini içerir (ör. "web.whatsapp.com")
        if (!BrowserKeys.Any(k => handler.Contains(k, StringComparison.OrdinalIgnoreCase))) return null;
        foreach (var app in All)
        {
            if (app._webHosts.Any(h => payload.Contains(h, StringComparison.OrdinalIgnoreCase)))
            {
                fromBrowser = true;
                return app;
            }
        }
        return null;
    }
}

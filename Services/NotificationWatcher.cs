using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Glint.Interop;

namespace Glint.Services;

public sealed record AppNotification(
    NotificationApp App,
    string Handler,
    string Title,
    string Body,
    string? Header,
    DateTime Arrived,
    string? AvatarPath,
    string? LaunchUri,
    long ArrivalTicks,
    bool FromBrowser);

/// <summary>
/// Windows'un bildirim veritabanını izler: tanınan uygulamalardan (Slack, WhatsApp, Discord...) gelen yeni
/// bildirimleri olay olarak bildirir ve Slack kartı için son Slack mesajını tutar.
/// Token veya uygulama izni gerekmez; ama sadece bildirim olarak gelen mesajlar görünür.
/// </summary>
public sealed class NotificationWatcher
{
    static readonly string DatabasePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Microsoft\Windows\Notifications\wpndatabase.db");

    const string Select =
        "SELECT n.ArrivalTime, h.PrimaryId, CAST(n.Payload AS TEXT) FROM Notification n " +
        "JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Type = 'toast' ";

    static readonly string WalPath = DatabasePath + "-wal";

    long _lastSeen = -1;
    long _lastSlackArrival = -1;
    bool _busy;
    (long, long, long) _stamp;
    DateTime _lastQueryUtc;

    public AppNotification? LatestSlack { get; private set; }

    /// <summary>Son Slack mesajı değişti (yeni geldi veya bildirim merkezinden silindi).</summary>
    public event Action? SlackChanged;

    /// <summary>Tanınan bir uygulamadan yeni bildirim geldi.</summary>
    public event Action<AppNotification>? Arrived;

    sealed record PollResult(long LastSeen, List<AppNotification> New, AppNotification? LatestSlack);

    public async void Refresh()
    {
        if (_busy) return;

        // Veritabanı değişmediyse sorgulama (Windows yeni bildirimi -wal dosyasına yazar).
        // Dosya zamanına körü körüne güvenmemek için yarım dakikada bir yine de bakılır.
        var stamp = ChangeStamp();
        if (_lastSeen >= 0 && stamp == _stamp && DateTime.UtcNow - _lastQueryUtc < TimeSpan.FromSeconds(30)) return;

        _busy = true;
        try
        {
            bool firstRun = _lastSeen < 0;
            var result = await Task.Run(() => Poll(_lastSeen));
            _lastSeen = result.LastSeen;
            _stamp = stamp;
            _lastQueryUtc = DateTime.UtcNow;

            long slackArrival = result.LatestSlack?.ArrivalTicks ?? 0;
            if (slackArrival != _lastSlackArrival)
            {
                _lastSlackArrival = slackArrival;
                LatestSlack = result.LatestSlack;
                SlackChanged?.Invoke();
            }

            // İlk okumada var olan bildirimler "yeni" değildir, sadece başlangıç noktasıdır.
            if (!firstRun)
                foreach (var notification in result.New) Arrived?.Invoke(notification);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            _busy = false;
        }
    }

    static (long, long, long) ChangeStamp()
    {
        try
        {
            var wal = new FileInfo(WalPath);
            return (File.GetLastWriteTimeUtc(DatabasePath).Ticks,
                wal.Exists ? wal.LastWriteTimeUtc.Ticks : 0, wal.Exists ? wal.Length : 0);
        }
        catch
        {
            return default;
        }
    }

    static PollResult Poll(long lastSeen)
    {
        if (!File.Exists(DatabasePath)) return new PollResult(Math.Max(lastSeen, 0), new(), null);

        var fresh = new List<AppNotification>();
        long newLast = lastSeen;

        if (lastSeen < 0)
        {
            var max = Sqlite.Query(DatabasePath, "SELECT MAX(ArrivalTime) FROM Notification");
            newLast = max.Count > 0 && long.TryParse(max[0][0], out long m) ? m : 0;
        }
        else
        {
            var rows = Sqlite.Query(DatabasePath, Select + $"AND n.ArrivalTime > {lastSeen} ORDER BY n.ArrivalTime ASC LIMIT 20");
            foreach (var row in rows)
            {
                if (!long.TryParse(row[0], out long arrival)) continue;
                newLast = Math.Max(newLast, arrival);
                var notification = Parse(arrival, row[1] ?? "", row[2]);
                if (notification != null) fresh.Add(notification);
            }
        }

        AppNotification? latestSlack = null;
        foreach (var row in Sqlite.Query(DatabasePath, Select + "AND h.PrimaryId LIKE '%slack%' ORDER BY n.ArrivalTime DESC LIMIT 1"))
        {
            if (long.TryParse(row[0], out long arrival)) latestSlack = Parse(arrival, row[1] ?? "", row[2]);
        }

        return new PollResult(newLast, fresh, latestSlack);
    }

    // Toast XML: <header title="çalışma alanı"/> ... <text>Başlık</text><text>Mesaj</text>
    //            <text placement="attribution">web.whatsapp.com</text><image src="avatar"/>
    static AppNotification? Parse(long arrival, string handler, string? xml)
    {
        if (string.IsNullOrEmpty(xml)) return null;

        var app = NotificationApp.Classify(handler, xml, out bool fromBrowser);
        if (app == null) return null;

        XDocument doc;
        try { doc = XDocument.Parse(xml.Trim('\0', '﻿', ' ')); }
        catch { return null; }

        var texts = doc.Descendants("text")
            .Where(t => (string?)t.Attribute("placement") != "attribution")
            .Select(t => t.Value.Trim())
            .Where(s => s.Length > 0)
            .ToList();
        if (texts.Count == 0) return null;

        string? header = doc.Descendants("header").FirstOrDefault()?.Attribute("title")?.Value;
        string? launch = doc.Root?.Attribute("launch")?.Value;
        var images = doc.Descendants("image").ToList();
        var logo = images.FirstOrDefault(i => (string?)i.Attribute("placement") == "appLogoOverride") ?? images.FirstOrDefault();

        return new AppNotification(
            app, handler,
            texts[0], string.Join(" ", texts.Skip(1)), header,
            DateTime.FromFileTimeUtc(arrival).ToLocalTime(),
            ToLocalFile(logo?.Attribute("src")?.Value),
            launch != null && launch.StartsWith("slack:", StringComparison.OrdinalIgnoreCase) ? launch : null,
            arrival, fromBrowser);
    }

    static string? ToLocalFile(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        try
        {
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.IsFile && File.Exists(uri.LocalPath))
                return uri.LocalPath;
            if (File.Exists(source)) return source;
        }
        catch
        {
            // geçersiz yol
        }
        return null;
    }
}

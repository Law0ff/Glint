using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;

namespace TopDock.Services;

/// <summary>
/// Claude aboneliğinin 5 saatlik ve haftalık kullanımını okur — Claude Code'un /usage ekranındaki rakamlar.
/// Claude Code'un yerel oturumunu (~/.claude/.credentials.json) kullanır ve isteği sadece api.anthropic.com'a gönderir.
/// Token'ı asla yenilemez veya değiştirmez (yenilemek Claude Code'un oturumunu bozabilir); süresi dolmuşsa
/// Claude Code bir sonraki açılışta yeniler, biz de son bilinen değerleri göstermeye devam ederiz.
/// Not: kullanılan uç nokta resmi olarak belgelenmemiştir, ileride değişebilir.
/// </summary>
public sealed class ClaudeUsageService : IUsageSource
{
    const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    DateTime _lastAttemptUtc = DateTime.MinValue;
    bool _busy;

    public UsageWindow? Session { get; private set; }
    public UsageWindow? Weekly { get; private set; }
    public string? Plan { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    static string CredentialsPath
    {
        get
        {
            string dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")
                         ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Path.Combine(dir, ".credentials.json");
        }
    }

    public async void Refresh(TimeSpan minInterval)
    {
        if (_busy || DateTime.UtcNow - _lastAttemptUtc < minInterval) return;
        _busy = true;
        _lastAttemptUtc = DateTime.UtcNow;
        try
        {
            await FetchAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Bağlanılamadı";
        }
        catch (Exception ex)
        {
            Error = "Okunamadı";
            App.Log(ex);
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    async Task FetchAsync()
    {
        var credentials = ReadCredentials();
        if (credentials == null)
        {
            Error = "Claude Code girişi yok";
            return;
        }

        Plan = credentials.Value.Plan;
        if (credentials.Value.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow)
        {
            Error = "Claude Code'u açınca güncellenir";
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Value.AccessToken);
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        request.Headers.UserAgent.ParseAdd("TopDock/0.1");

        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            Error = "Claude Code'u açınca güncellenir";
            return;
        }
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            Error = "Biraz sonra tekrar denenecek";
            return;
        }
        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Session = ReadWindow(json.RootElement, "five_hour");
        Weekly = ReadWindow(json.RootElement, "seven_day");
        Error = null;
    }

    static (string AccessToken, DateTimeOffset? ExpiresAt, string? Plan)? ReadCredentials()
    {
        try
        {
            if (!File.Exists(CredentialsPath)) return null;
            using var json = JsonDocument.Parse(File.ReadAllText(CredentialsPath));
            if (!json.RootElement.TryGetProperty("claudeAiOauth", out var oauth)) return null;

            string? token = oauth.TryGetProperty("accessToken", out var t) ? t.GetString() : null;
            if (string.IsNullOrEmpty(token)) return null;

            DateTimeOffset? expiresAt = oauth.TryGetProperty("expiresAt", out var e) && e.TryGetInt64(out long ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
                : null;

            string? subscription = oauth.TryGetProperty("subscriptionType", out var s) ? s.GetString() : null;
            string? tier = oauth.TryGetProperty("rateLimitTier", out var r) ? r.GetString() : null;
            return (token, expiresAt, FormatPlan(subscription, tier));
        }
        catch
        {
            return null;
        }
    }

    static string? FormatPlan(string? subscription, string? tier)
    {
        if (tier != null && tier.Contains("20x", StringComparison.OrdinalIgnoreCase)) return "Max 20x";
        if (tier != null && tier.Contains("5x", StringComparison.OrdinalIgnoreCase)) return "Max 5x";
        if (string.IsNullOrEmpty(subscription)) return null;
        return char.ToUpperInvariant(subscription[0]) + subscription[1..];
    }

    static UsageWindow? ReadWindow(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object) return null;

        double percent = window.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number
            ? u.GetDouble()
            : 0;

        DateTimeOffset? resetsAt = null;
        if (window.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            resetsAt = parsed;
        }
        return new UsageWindow(percent, resetsAt);
    }
}

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace TopDock.Services;

/// <summary>
/// ChatGPT aboneliğinin Codex limitlerini (5 saatlik + haftalık) okur — Codex CLI'ın /status ekranındaki rakamlar.
/// 1) Codex'in giriş dosyası (~/.codex/auth.json) varsa chatgpt.com'dan güncel değeri çeker.
/// 2) Olmazsa (ör. kimlik bilgisi sistem anahtarlığında) Codex'in yerel oturum kayıtlarındaki son değeri okur.
/// Token'ı asla yenilemez; bunu Codex kendisi yapar. Kullanılan uç nokta resmi olarak belgelenmemiştir.
/// </summary>
public sealed class CodexUsageService : IUsageSource
{
    const string UsageUrl = "https://chatgpt.com/backend-api/wham/usage";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    DateTime _lastAttemptUtc = DateTime.MinValue;
    bool _busy;

    public UsageWindow? Session { get; private set; }
    public UsageWindow? Weekly { get; private set; }
    public string? Plan { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    static string CodexHome => Environment.GetEnvironmentVariable("CODEX_HOME")
                               ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    public async void Refresh(TimeSpan minInterval)
    {
        if (_busy || DateTime.UtcNow - _lastAttemptUtc < minInterval) return;
        _busy = true;
        _lastAttemptUtc = DateTime.UtcNow;
        try
        {
            if (!Directory.Exists(CodexHome))
            {
                Error = "Codex CLI'ı kurup “codex login” ile ChatGPT hesabına giriş yap";
                return;
            }

            if (await TryFetchOnlineAsync()) return;
            if (await Task.Run(TryReadSessionLogs)) return;

            Error ??= "“codex login” ile ChatGPT hesabına giriş yap";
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

    // ---------------------------------------------------------------- 1) chatgpt.com

    async Task<bool> TryFetchOnlineAsync()
    {
        var auth = ReadAuth();
        if (auth == null) return false;

        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Value.AccessToken);
        if (auth.Value.AccountId != null) request.Headers.Add("ChatGPT-Account-Id", auth.Value.AccountId);
        request.Headers.UserAgent.ParseAdd("TopDock/0.1");

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Bağlanılamadı";
            return false;
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Error = "Codex'i açınca güncellenir";
                return false;
            }
            if (!response.IsSuccessStatusCode)
            {
                Error = $"ChatGPT yanıt vermedi ({(int)response.StatusCode})";
                return false;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Plan = FormatPlan(root.TryGetProperty("plan_type", out var p) ? p.GetString() : null);

            if (root.TryGetProperty("rate_limit", out var limits) && limits.ValueKind == JsonValueKind.Object)
            {
                Session = ReadOnlineWindow(limits, "primary_window");
                Weekly = ReadOnlineWindow(limits, "secondary_window");
            }
            Error = null;
            return true;
        }
    }

    static UsageWindow? ReadOnlineWindow(JsonElement limits, string name)
    {
        if (!limits.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        double percent = w.TryGetProperty("used_percent", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : 0;
        DateTimeOffset? resetsAt = w.TryGetProperty("reset_at", out var r) && r.TryGetInt64(out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        return new UsageWindow(percent, resetsAt);
    }

    static (string AccessToken, string? AccountId)? ReadAuth()
    {
        try
        {
            string path = Path.Combine(CodexHome, "auth.json");
            if (!File.Exists(path)) return null;

            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (!json.RootElement.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Object)
                return null;

            string? access = tokens.TryGetProperty("access_token", out var a) ? a.GetString() : null;
            if (string.IsNullOrEmpty(access)) return null;

            string? account = tokens.TryGetProperty("account_id", out var id) ? id.GetString() : null;
            if (string.IsNullOrEmpty(account) && tokens.TryGetProperty("id_token", out var idToken) && idToken.ValueKind == JsonValueKind.String)
                account = AccountIdFromJwt(idToken.GetString());

            return (access, account);
        }
        catch
        {
            return null;
        }
    }

    // id_token içindeki "https://api.openai.com/auth".chatgpt_account_id alanı
    static string? AccountIdFromJwt(string? jwt)
    {
        var parts = jwt?.Split('.');
        if (parts is not { Length: >= 2 }) return null;
        try
        {
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return json.RootElement.TryGetProperty("https://api.openai.com/auth", out var auth)
                   && auth.TryGetProperty("chatgpt_account_id", out var id)
                ? id.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- 2) yerel oturum kayıtları

    /// <summary>~/.codex/sessions altındaki en yeni rollout-*.jsonl dosyasından son "rate_limits" kaydını okur.</summary>
    bool TryReadSessionLogs()
    {
        string sessions = Path.Combine(CodexHome, "sessions");
        if (!Directory.Exists(sessions)) return false;

        var newest = new DirectoryInfo(sessions)
            .EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(5);

        foreach (var file in newest)
        {
            foreach (var line in TextFiles.TailLines(file.FullName).Reverse())
            {
                if (!line.Contains("\"rate_limits\"")) continue;
                try
                {
                    using var json = JsonDocument.Parse(line);
                    if (!TryFindRateLimits(json.RootElement, out var limits)) continue;

                    DateTimeOffset at = json.RootElement.TryGetProperty("timestamp", out var ts)
                                        && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                        ? t
                        : new DateTimeOffset(file.LastWriteTimeUtc);

                    Session = ReadLogWindow(limits, "primary", at);
                    Weekly = ReadLogWindow(limits, "secondary", at);
                    Error = $"son kayıt: {at.LocalDateTime:HH:mm}";
                    return Session != null || Weekly != null;
                }
                catch (JsonException)
                {
                    // yarım satır olabilir
                }
            }
        }
        return false;
    }

    static bool TryFindRateLimits(JsonElement root, out JsonElement limits)
    {
        if (root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("rate_limits", out limits) && limits.ValueKind == JsonValueKind.Object)
            return true;
        if (root.TryGetProperty("rate_limits", out limits) && limits.ValueKind == JsonValueKind.Object)
            return true;
        limits = default;
        return false;
    }

    static UsageWindow? ReadLogWindow(JsonElement limits, string name, DateTimeOffset loggedAt)
    {
        if (!limits.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        double percent = w.TryGetProperty("used_percent", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : 0;

        DateTimeOffset? resetsAt = null;
        if (w.TryGetProperty("resets_at", out var r) && r.TryGetInt64(out long epoch))
            resetsAt = DateTimeOffset.FromUnixTimeSeconds(epoch);
        else if (w.TryGetProperty("resets_in_seconds", out var s) && s.TryGetInt64(out long inSeconds))
            resetsAt = loggedAt.AddSeconds(inSeconds);

        // Kayıttan sonra pencere sıfırlandıysa kullanım artık 0'dır.
        if (resetsAt is { } reset && reset <= DateTimeOffset.UtcNow) percent = 0;
        return new UsageWindow(percent, resetsAt);
    }

    static string? FormatPlan(string? plan) => plan?.ToLowerInvariant() switch
    {
        null or "" => null,
        "plus" => "Plus",
        "pro" => "Pro",
        "team" => "Team",
        "business" => "Business",
        "enterprise" => "Enterprise",
        "edu" => "Edu",
        "free" => "Free",
        _ => char.ToUpperInvariant(plan![0]) + plan[1..],
    };
}

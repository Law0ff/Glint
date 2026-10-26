using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace TopDock.Services;

/// <param name="NeedsAttention">true: onay/yanıt bekliyor; false: iş bitti.</param>
/// <param name="HostWindow">Claude'un çalıştığı terminal/IDE penceresi (bulunamadıysa Zero).</param>
/// <param name="SessionId">Oturum kimliği: aynı olay hem hook'tan hem kayıt izleyiciden gelirse bir kez gösterilir.</param>
/// <param name="InEditor">Oturum VS Code/Cursor içinde (eklenti) çalışıyor; pencere bulunamazsa editör öne getirilir.</param>
public sealed record ClaudeEvent(bool NeedsAttention, string Title, string Body, IntPtr HostWindow,
    string? SessionId = null, bool InEditor = false);

/// <summary>
/// Claude Code hook'larının (Stop, Notification) gelen kutusuna bıraktığı olayları izler ve okunur hale getirir.
/// </summary>
public sealed class ClaudeEventService
{
    static readonly Regex PermissionPattern = new(@"permission to use (.+)$", RegexOptions.IgnoreCase);

    readonly Dispatcher _dispatcher;
    readonly ConcurrentDictionary<string, byte> _handled = new();
    FileSystemWatcher? _watcher;

    public ClaudeEventService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public event Action<ClaudeEvent>? Received;

    public void Start()
    {
        try
        {
            Directory.CreateDirectory(HookRelay.InboxFolder);
            // TopDock kapalıyken biriken eski olaylar artık anlamsız
            foreach (var stale in Directory.EnumerateFiles(HookRelay.InboxFolder)) TryDelete(stale);

            _watcher = new FileSystemWatcher(HookRelay.InboxFolder, "*.json") { NotifyFilter = NotifyFilters.FileName };
            _watcher.Created += (_, e) => Handle(e.FullPath);
            _watcher.Renamed += (_, e) => Handle(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    // FileSystemWatcher arka plan thread'inden çağırır.
    void Handle(string path)
    {
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !_handled.TryAdd(path, 0)) return;

        string? text = null;
        for (int attempt = 0; attempt < 5 && text == null; attempt++)
        {
            try { text = File.ReadAllText(path); }
            catch (IOException) { Thread.Sleep(40); }
            catch { break; }
        }
        TryDelete(path);
        if (text == null) return;

        try
        {
            var ev = Parse(text);
            if (ev != null) _dispatcher.InvokeAsync(() => Received?.Invoke(ev));
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    static ClaudeEvent? Parse(string text)
    {
        var root = JsonNode.Parse(text);
        var payload = root?["payload"];
        if (payload == null) return null;

        string evt = Str(payload, "hook_event_name") ?? "";
        var host = new IntPtr(root?["hostWindow"] is JsonValue h && h.TryGetValue<long>(out long handle) ? handle : 0);
        string? transcript = Str(payload, "transcript_path");
        string context = SessionTitle(transcript) ?? FolderName(Str(payload, "cwd")) ?? "Claude Code";
        string? session = Str(payload, "session_id");

        if (evt == "Notification")
        {
            string message = Str(payload, "message") ?? "";
            bool permission = message.Contains("permission", StringComparison.OrdinalIgnoreCase);
            string title = permission ? "Claude onay bekliyor" : "Claude seni bekliyor";
            return new ClaudeEvent(true, $"{title} · {context}", Translate(message), host, session);
        }

        if (evt == "Stop")
        {
            string body = Str(payload, "last_assistant_message") ?? LastAssistantText(transcript) ?? "Yanıt hazır";
            return new ClaudeEvent(false, $"Claude bitti · {context}", Summarize(body), host, session);
        }

        return null;
    }

    static string Translate(string message)
    {
        var match = PermissionPattern.Match(message);
        if (match.Success) return $"{match.Groups[1].Value.Trim()} kullanmak için izin istiyor";
        if (message.Contains("waiting for your input", StringComparison.OrdinalIgnoreCase)) return "Senden yanıt bekliyor";
        return message;
    }

    /// <summary>Claude'un oturuma verdiği başlık (kayıttaki son "ai-title" satırı).</summary>
    static string? SessionTitle(string? transcript)
    {
        foreach (var line in Tail(transcript).Reverse())
        {
            if (!line.Contains("\"ai-title\"")) continue;
            try
            {
                using var json = JsonDocument.Parse(line);
                if (json.RootElement.TryGetProperty("aiTitle", out var title) && title.GetString() is { Length: > 0 } t)
                    return t.Length > 48 ? t[..47] + "…" : t;
            }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>Kayıttaki son asistan mesajının metni (araç çağrıları hariç).</summary>
    static string? LastAssistantText(string? transcript)
    {
        foreach (var line in Tail(transcript).Reverse())
        {
            if (!line.Contains("\"assistant\"")) continue;
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (!root.TryGetProperty("type", out var type) || type.GetString() != "assistant") continue;
                if (!root.TryGetProperty("message", out var message) || !message.TryGetProperty("content", out var content)
                    || content.ValueKind != JsonValueKind.Array) continue;

                var texts = content.EnumerateArray()
                    .Where(block => block.TryGetProperty("type", out var t) && t.GetString() == "text")
                    .Select(block => block.TryGetProperty("text", out var s) ? s.GetString() : null)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToList();
                if (texts.Count > 0) return string.Join("\n", texts);
            }
            catch (JsonException) { }
        }
        return null;
    }

    static string[] Tail(string? path)
    {
        try { return path != null && File.Exists(path) ? TextFiles.TailLines(path) : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>İlk anlamlı satırı Markdown işaretlerinden arındırıp kısaltır.</summary>
    static string Summarize(string text)
    {
        string line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("```")) ?? "";
        line = Regex.Replace(line, @"^[#>\-\*\s]+", "");
        line = line.Replace("**", "").Replace("`", "");
        line = Regex.Replace(line, @"\s+", " ").Trim();
        return line.Length > 160 ? line[..159] + "…" : line;
    }

    static string? FolderName(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path.TrimEnd('\\', '/'));

    static string? Str(JsonNode node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}

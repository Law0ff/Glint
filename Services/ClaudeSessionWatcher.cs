using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace TopDock.Services;

/// <summary>
/// Bilgisayardaki TÜM Claude Code oturumlarını izler: her oturum konuşma kaydını ~/.claude/projects altına yazar.
/// Bir oturumda Claude'un yanıtı bitince (son asistan mesajı "end_turn") haber verir.
/// Kurulum/hook gerekmez; açık olan ve sonradan açılan bütün oturumları (terminal, VS Code, masaüstü) kapsar.
/// </summary>
public sealed class ClaudeSessionWatcher
{
    const int SettleMilliseconds = 1200; // Claude son satırları peş peşe yazar; yazma bitince değerlendir

    readonly Dispatcher _dispatcher;
    readonly ConcurrentDictionary<string, Timer> _settleTimers = new();
    readonly ConcurrentDictionary<string, string> _lastNotified = new();
    readonly ConcurrentDictionary<string, string> _titles = new();
    FileSystemWatcher? _watcher;

    public ClaudeSessionWatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Bir oturumda Claude'un yanıtı bitti.</summary>
    public event Action<ClaudeEvent>? Finished;

    /// <summary>Bir oturum çalışıyor; parametre oturumun klasörü (cwd). "Çalışılan repo"yu bulmak için.</summary>
    public event Action<string>? Activity;

    static string ProjectsFolder => Path.Combine(
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"),
        "projects");

    public void Start()
    {
        try
        {
            Directory.CreateDirectory(ProjectsFolder);
            _watcher = new FileSystemWatcher(ProjectsFolder, "*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                InternalBufferSize = 64 * 1024,
            };
            _watcher.Changed += (_, e) => Schedule(e.FullPath);
            _watcher.Created += (_, e) => Schedule(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    void Schedule(string path)
    {
        _settleTimers.AddOrUpdate(path,
            p => new Timer(_ => Evaluate(p), null, SettleMilliseconds, Timeout.Infinite),
            (_, timer) =>
            {
                timer.Change(SettleMilliseconds, Timeout.Infinite);
                return timer;
            });
    }

    // Arka plan thread'i
    void Evaluate(string path)
    {
        try
        {
            var lines = TextFiles.TailLines(path, 128 * 1024);
            ReportActivity(lines);
            var turn = FinishedTurn(lines);
            if (turn == null) return;

            var (messageId, timestamp, text, cwd, entrypoint) = turn.Value;
            if (_lastNotified.TryGetValue(path, out var last) && last == messageId) return;
            _lastNotified[path] = messageId;
            if (DateTimeOffset.UtcNow - timestamp > TimeSpan.FromMinutes(2)) return; // eski kayıt (ör. açılışta)

            string title = SessionTitle(path, lines) ?? FolderName(cwd) ?? "Claude Code";

            // Terminal (cli): başlığı oturum adı olan pencere. VS Code/Cursor eklentisi: başlığında proje klasörü
            // geçen editör penceresi. VS Code'un kendi terminalinde çalışan cli de editörde aranır.
            bool inEditor = entrypoint != null && entrypoint != "cli";
            string? folder = FolderName(cwd);
            var host = inEditor
                ? FindEditorWindow(folder)
                : FindWindowWithTitle(title) is var t && t != IntPtr.Zero ? t : FindEditorWindow(folder);

            var ev = new ClaudeEvent(false, $"Claude bitti · {title}", Summarize(text), host,
                Path.GetFileNameWithoutExtension(path), inEditor);
            _dispatcher.InvokeAsync(() => Finished?.Invoke(ev));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // dosya o an yazılıyor olabilir; bir sonraki değişiklikte tekrar bakılır
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    /// <summary>
    /// Kaydın sonu "tamamlanmış tur" mu? En yeni kullanıcı/asistan satırı (yan ajanlar hariç) end_turn ile biten
    /// bir asistan mesajıysa evet. Ardından kullanıcı satırı (yeni istek veya araç sonucu) geldiyse tur sürüyor demektir.
    /// </summary>
    static (string MessageId, DateTimeOffset Timestamp, string Text, string? Cwd, string? Entrypoint)? FinishedTurn(string[] lines)
    {
        string? messageId = null;
        DateTimeOffset timestamp = default;
        string? cwd = null, entrypoint = null;
        var texts = new List<string>();

        for (int i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].Contains("\"type\"")) continue;
            using var json = JsonDocument.Parse(lines[i]);
            var root = json.RootElement;
            string? type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type is not ("user" or "assistant")) continue; // başlık, mod, ek vb. meta satırlar
            if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) continue;

            if (messageId == null)
            {
                // En yeni anlamlı satır
                if (type != "assistant" || !root.TryGetProperty("message", out var message)) return null;
                string? stop = message.TryGetProperty("stop_reason", out var s) ? s.GetString() : null;
                if (stop != "end_turn") return null;

                messageId = message.TryGetProperty("id", out var id) ? id.GetString() : null;
                if (messageId == null) return null;
                timestamp = root.TryGetProperty("timestamp", out var ts)
                            && DateTimeOffset.TryParse(ts.GetString(), out var parsed) ? parsed : DateTimeOffset.UtcNow;
                cwd = root.TryGetProperty("cwd", out var c) ? c.GetString() : null;
                entrypoint = root.TryGetProperty("entrypoint", out var ep) ? ep.GetString() : null;
                CollectText(message, texts);
                continue;
            }

            // Aynı mesajın diğer parçaları (her içerik bloğu ayrı satıra yazılır)
            if (type == "assistant" && root.TryGetProperty("message", out var part)
                && part.TryGetProperty("id", out var partId) && partId.GetString() == messageId)
            {
                CollectText(part, texts);
                continue;
            }
            break;
        }

        if (messageId == null) return null;
        texts.Reverse();
        return (messageId, timestamp, string.Join("\n", texts), cwd, entrypoint);
    }

    static readonly Regex CwdPattern = new("\"cwd\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");

    /// <summary>Kayıttaki en yeni "cwd" alanını oturumun çalıştığı klasör olarak bildirir.</summary>
    void ReportActivity(string[] lines)
    {
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var match = CwdPattern.Match(lines[i]);
            if (!match.Success) continue;
            string cwd = Regex.Unescape(match.Groups[1].Value);
            Activity?.Invoke(cwd);
            return;
        }
    }

    static void CollectText(JsonElement message, List<string> texts)
    {
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var block in content.EnumerateArray())
        {
            if (block.TryGetProperty("type", out var bt) && bt.GetString() == "text"
                && block.TryGetProperty("text", out var tx) && tx.GetString() is { Length: > 0 } s)
                texts.Add(s);
        }
    }

    /// <summary>Claude'un oturuma verdiği başlık (kayıttaki son "ai-title" satırı); bulunca önbelleğe alınır.</summary>
    string? SessionTitle(string path, string[] tail)
    {
        string? title = FindTitle(tail);
        if (title == null && !_titles.ContainsKey(path))
        {
            try { title = FindTitle(File.ReadAllLines(path)); } // başlık kuyrukta yoksa bir kez tüm dosyaya bak
            catch { /* yok say */ }
        }
        if (title != null) _titles[path] = title;
        return title ?? _titles.GetValueOrDefault(path);
    }

    static string? FindTitle(IEnumerable<string> lines)
    {
        foreach (var line in lines.Reverse())
        {
            if (!line.Contains("\"ai-title\"")) continue;
            try
            {
                using var json = JsonDocument.Parse(line);
                if (json.RootElement.TryGetProperty("aiTitle", out var t) && t.GetString() is { Length: > 0 } s)
                    return s.Length > 48 ? s[..47] + "…" : s;
            }
            catch (JsonException) { }
        }
        return null;
    }

    static string Summarize(string text)
    {
        string line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("```")) ?? "";
        line = Regex.Replace(line, @"^[#>\-\*\s]+", "").Replace("**", "").Replace("`", "");
        line = Regex.Replace(line, @"\s+", " ").Trim();
        if (line.Length == 0) return "Yanıt hazır";
        return line.Length > 160 ? line[..159] + "…" : line;
    }

    static string? FolderName(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path.TrimEnd('\\', '/'));

    // ---------------------------------------------------------------- oturumun penceresini bulma

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    /// <summary>VS Code ve türevleri (süreç adları).</summary>
    public static readonly string[] EditorProcesses = { "Code", "Code - Insiders", "Cursor", "Windsurf", "VSCodium" };

    /// <summary>
    /// Claude Code terminal başlığını oturum başlığı yapar (ör. "◐ Cool dock uygulaması windows").
    /// Başlığı bu oturumu gösteren pencereyi bulur; o sekme açık değilse bulunamaz (Zero).
    /// </summary>
    static IntPtr FindWindowWithTitle(string sessionTitle)
    {
        string needle = sessionTitle.TrimEnd('…');
        return needle.Length < 4 ? IntPtr.Zero : FindWindow((title, _) => title.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Başlığında proje klasörünün adı geçen VS Code/Cursor penceresi
    /// (VS Code başlığı varsayılan olarak "dosya - klasör - Visual Studio Code" biçimindedir).
    /// </summary>
    static IntPtr FindEditorWindow(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return IntPtr.Zero;
        return FindWindow((title, pid) =>
        {
            if (!title.Contains(folder, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                return EditorProcesses.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });
    }

    static IntPtr FindWindow(Func<string, uint, bool> match)
    {
        IntPtr found = IntPtr.Zero;
        var buffer = new StringBuilder(512);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            buffer.Clear();
            if (GetWindowText(hwnd, buffer, buffer.Capacity) == 0) return true;
            Interop.Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (match(buffer.ToString(), pid))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}

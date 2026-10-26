using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Glint.Services;

/// <summary>
/// Claude Code'un kullanıcı ayarlarına (~/.claude/settings.json) Glint bildirim hook'larını ekler/kaldırır.
/// Mevcut ayarlar ve başka hook'lar korunur; sadece Glint'a ait girişlere dokunulur.
/// Hook'lar async çalışır: Claude Code beklemez, yavaşlamaz.
/// </summary>
public static class ClaudeHookInstaller
{
    static readonly string[] Events = { "Stop", "Notification" };

    static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static string SettingsPath => Path.Combine(
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"),
        "settings.json");

    public static bool IsInstalled()
    {
        try
        {
            var root = Load();
            return Events.All(e => root?["hooks"]?[e] is JsonArray groups && groups.Any(IsOurs));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Kurulu hook'un çalıştırdığı exe yolu (yoksa null). Eski bir konumu gösteriyorsa güncellemek gerekir.</summary>
    public static string? InstalledCommand()
    {
        try
        {
            var root = Load();
            if (root?["hooks"]?["Stop"] is not JsonArray groups) return null;
            var ours = groups.FirstOrDefault(IsOurs);
            return (ours?["hooks"] as JsonArray)?.FirstOrDefault()?["command"]?.ToString();
        }
        catch
        {
            return null;
        }
    }

    public static void Install()
    {
        var root = Load() ?? new JsonObject();
        if (root["hooks"] is not JsonObject hooks)
        {
            hooks = new JsonObject();
            root["hooks"] = hooks;
        }

        string exe = (Environment.ProcessPath ?? throw new InvalidOperationException("Uygulama yolu bulunamadı"))
            .Replace('\\', '/');

        foreach (var evt in Events)
        {
            if (hooks[evt] is not JsonArray groups)
            {
                groups = new JsonArray();
                hooks[evt] = groups;
            }
            RemoveOurs(groups);
            groups.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = exe,
                    ["args"] = new JsonArray("--hook", "claude"),
                    ["async"] = true,
                    ["timeout"] = 10,
                }),
            });
        }
        Save(root);
    }

    public static void Uninstall()
    {
        var root = Load();
        if (root?["hooks"] is not JsonObject hooks) return;

        foreach (var evt in Events)
        {
            if (hooks[evt] is not JsonArray groups) continue;
            RemoveOurs(groups);
            if (groups.Count == 0) hooks.Remove(evt);
        }
        if (hooks.Count == 0) root.Remove("hooks");
        Save(root);
    }

    // Uygulamanın eski adı (TopDock) ile kurulmuş hook'lar da bizimdir: "Bu kopyaya bağla" onları günceller
    static readonly string[] ExeNames = { "Glint", "TopDock" };

    /// <summary>Grup, Glint.exe'yi --hook ile çağıran bir komut içeriyorsa bizimdir.</summary>
    static bool IsOurs(JsonNode? group) =>
        group?["hooks"] is JsonArray commands && commands.Any(c =>
            ExeNames.Any(name => (c?["command"]?.ToString() ?? "").Contains(name, StringComparison.OrdinalIgnoreCase))
            && (c?["args"]?.ToJsonString() ?? c?["command"]?.ToString() ?? "").Contains("--hook"));

    static void RemoveOurs(JsonArray groups)
    {
        for (int i = groups.Count - 1; i >= 0; i--)
            if (IsOurs(groups[i])) groups.RemoveAt(i);
    }

    static JsonObject? Load() =>
        File.Exists(SettingsPath)
            ? JsonNode.Parse(File.ReadAllText(SettingsPath), documentOptions: ReadOptions) as JsonObject
            : null;

    static void Save(JsonObject root)
    {
        string path = SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // İlk değişiklikten önce bir kez yedek al
        string backup = path + ".glint-backup";
        if (File.Exists(path) && !File.Exists(backup)) File.Copy(path, backup);

        string temp = path + ".glint-tmp";
        File.WriteAllText(temp, root.ToJsonString(WriteOptions));
        File.Move(temp, path, overwrite: true);
    }
}

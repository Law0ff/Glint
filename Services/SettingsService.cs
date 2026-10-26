using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using TopDock.Models;

namespace TopDock.Services;

public static class SettingsService
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        // Türkçe karakterler "İ" yerine okunur halde yazılsın (dosya elle düzenleniyor)
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TopDock");

    public static string FilePath { get; } = Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        if (File.Exists(FilePath))
        {
            try
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (settings != null)
                {
                    settings.Items ??= new();
                    return settings;
                }
            }
            catch (Exception ex)
            {
                // Bozuk dosyayı kaybetmemek için yedekle, sonra varsayılanla devam et.
                App.Log(ex);
                try { File.Copy(FilePath, FilePath + ".bak", overwrite: true); } catch { }
            }
        }

        var defaults = CreateDefault();
        Save(defaults);
        return defaults;
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    static AppSettings CreateDefault()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var candidates = new (string Path, string? Name)[]
        {
            (Path.Combine(windows, "explorer.exe"), "Dosya Gezgini"),
            (Path.Combine(programFiles, @"Google\Chrome\Application\chrome.exe"), null),
            (Path.Combine(programFilesX86, @"Microsoft\Edge\Application\msedge.exe"), null),
            (Path.Combine(localAppData, @"Programs\Microsoft VS Code\Code.exe"), null),
            (Path.Combine(programFiles, @"Unity Hub\Unity Hub.exe"), "Unity Hub"),
            (Path.Combine(programFiles, @"Blackmagic Design\DaVinci Resolve\Resolve.exe"), "DaVinci Resolve"),
            (Path.Combine(appData, @"Spotify\Spotify.exe"), "Spotify"),
            (Path.Combine(profile, "Downloads"), "İndirilenler"),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Belgeler"),
        };

        var settings = new AppSettings();
        foreach (var (path, name) in candidates)
        {
            if (File.Exists(path) || Directory.Exists(path))
                settings.Items.Add(DockItem.FromPath(path, name));
        }
        return settings;
    }
}

using System;
using System.Diagnostics;
using System.IO;

namespace TopDock.Models;

public sealed class DockItem
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";

    public static DockItem FromPath(string path, string? name = null)
    {
        return new DockItem { Path = path, Name = name ?? GuessName(path) };
    }

    static string GuessName(string path)
    {
        if (Directory.Exists(path))
            return new DirectoryInfo(path).Name;

        string name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description))
                    name = description.Trim();
            }
            catch
            {
                // sürüm bilgisi okunamazsa dosya adıyla devam
            }
        }
        return name;
    }
}

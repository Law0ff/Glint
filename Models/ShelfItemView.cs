using System.IO;
using System.Windows.Media;
using TopDock.Services;

namespace TopDock.Models;

/// <summary>Raftaki bir dosya: resimlerde içerik önizlemesi, diğerlerinde dosya ikonu.</summary>
public sealed class ShelfItemView
{
    public ShelfItemView(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Thumbnail = IconService.GetIcon(path, 128, thumbnail: true);
    }

    public string Path { get; }
    public string Name { get; }
    public ImageSource? Thumbnail { get; }
    public bool Exists => File.Exists(Path) || Directory.Exists(Path);
}

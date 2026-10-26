using System;
using System.IO;
using System.Linq;
using System.Text;

namespace TopDock.Services;

internal static class TextFiles
{
    /// <summary>Büyük bir metin dosyasının (ör. JSONL kayıt) sadece son kısmını satır satır okur.</summary>
    public static string[] TailLines(string path, int maxBytes = 256 * 1024)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long start = Math.Max(0, stream.Length - maxBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return start > 0 ? lines.Skip(1).ToArray() : lines; // ilk satır yarım kesilmiş olabilir
    }
}

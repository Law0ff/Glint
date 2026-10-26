using System;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using TopDock.Interop;

namespace TopDock.Services;

/// <summary>
/// Windows'un "Ekran Görüntüleri" klasörünü izler (Win+Shift+S / Ekran Alıntısı Aracı ve Win+PrtSc buraya kaydeder)
/// ve yeni görüntü gelince haber verir.
/// </summary>
public sealed class ScreenshotWatcher
{
    readonly Dispatcher _dispatcher;
    FileSystemWatcher? _watcher;

    public ScreenshotWatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public event Action<string>? Captured;

    public string? Folder { get; private set; }

    public void Start()
    {
        try
        {
            Folder = Native.KnownFolder(Native.FOLDERID_Screenshots)
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            if (!Directory.Exists(Folder)) return;

            _watcher = new FileSystemWatcher(Folder) { NotifyFilter = NotifyFilters.FileName };
            _watcher.Created += (_, e) => OnCreated(e.FullPath);
            _watcher.Renamed += (_, e) => OnCreated(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    // Arka plan thread'i: dosya yazılmayı bitirene kadar bekle, sonra UI'a haber ver.
    void OnCreated(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg")) return;

        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                _dispatcher.InvokeAsync(() => Captured?.Invoke(path));
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
            catch
            {
                return;
            }
        }
    }
}

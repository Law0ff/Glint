using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TopDock.Services;

/// <summary>
/// Windows'un medya oturumunu (Spotify, tarayıcı, VLC vb. — ses tuşlarıyla kontrol edilebilen her şey) takip eder.
/// </summary>
public sealed class MediaService
{
    readonly Dispatcher _dispatcher;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;

    public MediaService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public event Action? Changed;

    public bool HasSession => _session != null;
    public string? Title { get; private set; }
    public string? Artist { get; private set; }
    public bool IsPlaying { get; private set; }
    public BitmapSource? Thumbnail { get; private set; }

    // Zaman çizelgesi (Spotify, YouTube vb. bildirir; bildirmeyen uygulamada Duration sıfır kalır)
    TimeSpan _position;
    DateTimeOffset _positionUpdated;
    public TimeSpan Duration { get; private set; }
    public bool CanSeek { get; private set; }

    /// <summary>Şu anki konum: son bildirilen konum + o andan beri geçen süre (çalıyorsa).</summary>
    public TimeSpan Position
    {
        get
        {
            var position = IsPlaying ? _position + (DateTimeOffset.Now - _positionUpdated) : _position;
            if (position < TimeSpan.Zero) return TimeSpan.Zero;
            return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
        }
    }

    public async Task InitAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => _dispatcher.InvokeAsync(AttachCurrentSession);
            AttachCurrentSession();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    void AttachCurrentSession()
    {
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        _session = _manager?.GetCurrentSession();

        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }
        RefreshTimeline();
        _ = RefreshPropertiesAsync();
    }

    void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        => _dispatcher.InvokeAsync(() =>
        {
            RefreshTimeline();
            Changed?.Invoke();
        });

    void RefreshTimeline()
    {
        try
        {
            var timeline = _session?.GetTimelineProperties();
            if (timeline == null)
            {
                Duration = TimeSpan.Zero;
                CanSeek = false;
                return;
            }
            Duration = timeline.EndTime - timeline.StartTime;
            _position = timeline.Position - timeline.StartTime;
            _positionUpdated = timeline.LastUpdatedTime;
            CanSeek = timeline.MaxSeekTime > timeline.MinSeekTime;
        }
        catch
        {
            Duration = TimeSpan.Zero;
        }
    }

    public async void Seek(TimeSpan position)
    {
        try
        {
            if (_session == null) return;
            // Hemen tepki versin diye yerelde de güncelle; uygulama onaylayınca zaman çizelgesi olayı gelir.
            _position = position;
            _positionUpdated = DateTimeOffset.Now;
            await _session.TryChangePlaybackPositionAsync(position.Ticks);
        }
        catch
        {
            // bazı uygulamalar sarmayı desteklemez
        }
    }

    // WinRT olayları arka plan thread'inden gelir; UI thread'ine aktarıyoruz.
    void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        => _dispatcher.InvokeAsync(() => _ = RefreshPropertiesAsync());

    void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        => _dispatcher.InvokeAsync(RefreshPlayback);

    async Task RefreshPropertiesAsync()
    {
        var session = _session;
        if (session == null)
        {
            Title = Artist = null;
            Thumbnail = null;
            IsPlaying = false;
            Changed?.Invoke();
            return;
        }

        try
        {
            var properties = await session.TryGetMediaPropertiesAsync();
            if (session != _session) return;
            Title = properties?.Title;
            Artist = properties?.Artist;

            var thumbnail = properties?.Thumbnail != null ? await LoadThumbnailAsync(properties.Thumbnail) : null;
            if (session != _session) return;
            Thumbnail = thumbnail;
        }
        catch
        {
            // oturum bu arada kapanmış olabilir
        }
        RefreshPlayback();
    }

    void RefreshPlayback()
    {
        try
        {
            bool wasPlaying = IsPlaying;
            IsPlaying = _session?.GetPlaybackInfo()?.PlaybackStatus ==
                        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            // Duraklatınca konumu dondur (yoksa çubuk ilerlemeye devam ederdi)
            if (wasPlaying && !IsPlaying) RefreshTimeline();
        }
        catch
        {
            IsPlaying = false;
        }
        Changed?.Invoke();
    }

    static async Task<BitmapSource?> LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            using var input = stream.AsStreamForRead();
            using var memory = new MemoryStream();
            await input.CopyToAsync(memory);
            memory.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 160;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Demo: adı <paramref name="appKey"/> içeren uygulamanın (ör. "Spotify") oturumunu çalar, çalan diğerlerini duraklatır.
    /// Uygulama bulunamazsa null; bulunursa duraklatılan diğer oturumlar (sonra geri açmak için).
    /// </summary>
    public async Task<List<GlobalSystemMediaTransportControlsSession>?> SoloPlayAsync(string appKey)
    {
        if (_manager == null) return null;
        var sessions = _manager.GetSessions();
        var target = sessions.FirstOrDefault(s => s.SourceAppUserModelId.Contains(appKey, StringComparison.OrdinalIgnoreCase));
        if (target == null) return null;

        var paused = new List<GlobalSystemMediaTransportControlsSession>();
        foreach (var session in sessions)
        {
            if (session == target) continue;
            try
            {
                if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    await session.TryPauseAsync();
                    paused.Add(session);
                }
            }
            catch { }
        }
        await target.TryPlayAsync();
        return paused;
    }

    /// <summary>Demo sonu: uygulamayı duraklat, başta duraklatılanları kaldığı yerden devam ettir.</summary>
    public async Task RestoreAfterSoloAsync(string appKey, IEnumerable<GlobalSystemMediaTransportControlsSession> paused)
    {
        try
        {
            var target = _manager?.GetSessions()
                .FirstOrDefault(s => s.SourceAppUserModelId.Contains(appKey, StringComparison.OrdinalIgnoreCase));
            if (target != null) await target.TryPauseAsync();
            foreach (var session in paused) await session.TryPlayAsync();
        }
        catch { }
    }

    public async void TogglePlayPause()
    {
        try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { }
    }

    public async void Next()
    {
        try { if (_session != null) await _session.TrySkipNextAsync(); } catch { }
    }

    public async void Previous()
    {
        try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { }
    }
}

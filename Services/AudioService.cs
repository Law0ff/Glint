using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using TopDock.Interop;

namespace TopDock.Services;

/// <summary>
/// Varsayılan hoparlörün sesini ve varsayılan mikrofonun sessizliğini izler/değiştirir.
/// Windows değişiklikleri anında bildirir (klavye ses tuşları, ses menüsü, başka uygulamalar).
/// </summary>
public sealed class AudioService
{
    const int ClsctxAll = 23;

    readonly Dispatcher _dispatcher;
    readonly VolumeCallback _speakerCallback;
    readonly VolumeCallback _micCallback;
    readonly DeviceCallback _deviceCallback;
    Guid _context = Guid.NewGuid();

    IMMDeviceEnumerator? _enumerator;
    IAudioEndpointVolume? _speaker, _mic;

    public AudioService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        // Geri çağırmalar Windows'un ses thread'inden gelir; UI thread'ine aktarıyoruz.
        _speakerCallback = new VolumeCallback((volume, muted) => _dispatcher.InvokeAsync(() => OnSpeaker(volume, muted)));
        _micCallback = new VolumeCallback((_, muted) => _dispatcher.InvokeAsync(() => OnMic(muted)));
        _deviceCallback = new DeviceCallback((flow, role, id) => _dispatcher.InvokeAsync(() => OnDefaultDeviceChanged(flow, role, id)));
    }

    string? _speakerId;

    /// <summary>Varsayılan ses çıkışı değişti (ör. kulaklık bağlandı). Parametre: cihazın adı.</summary>
    public event Action<string>? OutputDeviceChanged;

    public float Volume { get; private set; }
    public bool Muted { get; private set; }
    public bool HasMic => _mic != null;
    public bool MicMuted { get; private set; }

    /// <summary>Ses seviyesi veya sessiz durumu değişti.</summary>
    public event Action? VolumeChanged;

    /// <summary>Mikrofon sessize alındı/açıldı ya da varsayılan mikrofon değişti.</summary>
    public event Action? MicChanged;

    public void Start()
    {
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
            AttachSpeaker();
            AttachMic();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    public void StepVolume(int notches)
    {
        if (_speaker == null || _speaker.GetMasterVolumeLevelScalar(out float current) != 0) return;
        float next = Math.Clamp(current + notches * 0.02f, 0f, 1f);
        if (Muted && notches > 0) _speaker.SetMute(false, ref _context);
        _speaker.SetMasterVolumeLevelScalar(next, ref _context);
    }

    /// <summary>Ses seviyesini doğrudan ayarlar (0..1). Sessizdeyken ses açılırsa sessizlik de kalkar.</summary>
    public void SetVolume(float level)
    {
        if (_speaker == null) return;
        level = Math.Clamp(level, 0f, 1f);
        if (Muted && level > 0) _speaker.SetMute(false, ref _context);
        _speaker.SetMasterVolumeLevelScalar(level, ref _context);
    }

    public void ToggleMute()
    {
        if (_speaker == null || _speaker.GetMute(out bool muted) != 0) return;
        _speaker.SetMute(!muted, ref _context);
    }

    public void ToggleMic()
    {
        if (_mic == null || _mic.GetMute(out bool muted) != 0) return;
        _mic.SetMute(!muted, ref _context);
    }

    void OnSpeaker(float volume, bool muted)
    {
        Volume = volume;
        Muted = muted;
        VolumeChanged?.Invoke();
    }

    void OnMic(bool muted)
    {
        // Mikrofon seviyesi değişince de bildirim gelir; sadece sessizlik değişimi bizi ilgilendiriyor.
        if (muted == MicMuted) return;
        MicMuted = muted;
        MicChanged?.Invoke();
    }

    void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? deviceId)
    {
        if (flow == EDataFlow.Render && role == ERole.Multimedia)
        {
            AttachSpeaker();
            // Windows aynı değişikliği birden çok kez bildirebilir; gerçekten değiştiyse haber ver.
            if (deviceId != null && deviceId != _speakerId)
            {
                _speakerId = deviceId;
                if (DeviceName(deviceId) is { } name) OutputDeviceChanged?.Invoke(name);
            }
        }
        if (flow == EDataFlow.Capture && role == ERole.Communications)
        {
            AttachMic();
            MicChanged?.Invoke();
        }
    }

    /// <summary>Cihazın Windows'taki adı, ör. "Hoparlör (JBL Go 3)".</summary>
    string? DeviceName(string deviceId)
    {
        if (_enumerator == null || _enumerator.GetDevice(deviceId, out var device) != 0 || device == null) return null;
        try
        {
            if (device.OpenPropertyStore(0 /* STGM_READ */, out var store) != 0 || store == null) return null;
            try
            {
                var key = PropVariantNative.FriendlyName;
                if (store.GetValue(ref key, out var value) != 0) return null;
                try { return value.AsString(); }
                finally { PropVariantNative.PropVariantClear(ref value); }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    void AttachSpeaker()
    {
        Detach(ref _speaker, _speakerCallback);
        if (_speakerId == null && _enumerator != null
            && _enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var current) == 0 && current != null)
        {
            // Başlangıçtaki cihazı kaydet; sadece sonraki değişikliklerde bildirim çıkar.
            current.GetId(out _speakerId);
            Marshal.ReleaseComObject(current);
        }
        _speaker = ActivateDefault(EDataFlow.Render, ERole.Multimedia);
        if (_speaker == null) return;
        _speaker.RegisterControlChangeNotify(_speakerCallback);
        _speaker.GetMasterVolumeLevelScalar(out float volume);
        _speaker.GetMute(out bool muted);
        Volume = volume;
        Muted = muted;
    }

    void AttachMic()
    {
        Detach(ref _mic, _micCallback);
        _mic = ActivateDefault(EDataFlow.Capture, ERole.Communications);
        if (_mic == null)
        {
            MicMuted = false;
            return;
        }
        _mic.RegisterControlChangeNotify(_micCallback);
        _mic.GetMute(out bool muted);
        MicMuted = muted;
    }

    static void Detach(ref IAudioEndpointVolume? endpoint, VolumeCallback callback)
    {
        if (endpoint == null) return;
        try { endpoint.UnregisterControlChangeNotify(callback); } catch { }
        Marshal.ReleaseComObject(endpoint);
        endpoint = null;
    }

    IAudioEndpointVolume? ActivateDefault(EDataFlow flow, ERole role)
    {
        if (_enumerator == null || _enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null)
            return null;
        try
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            return device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object instance) == 0
                ? instance as IAudioEndpointVolume
                : null;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    [ComVisible(true)]
    public sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        readonly Action<float, bool> _handler;
        public VolumeCallback(Action<float, bool> handler) => _handler = handler;

        // AUDIO_VOLUME_NOTIFICATION_DATA: Guid(16) | BOOL bMuted(4) | float fMasterVolume(4) | ...
        // Veri sadece çağrı süresince geçerli; hemen okuyoruz.
        public int OnNotify(IntPtr data)
        {
            bool muted = Marshal.ReadInt32(data, 16) != 0;
            float volume = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
            _handler(volume, muted);
            return 0;
        }
    }

    [ComVisible(true)]
    public sealed class DeviceCallback : IMMNotificationClient
    {
        readonly Action<EDataFlow, ERole, string?> _onDefaultChanged;
        public DeviceCallback(Action<EDataFlow, ERole, string?> onDefaultChanged) => _onDefaultChanged = onDefaultChanged;

        public int OnDeviceStateChanged(string deviceId, int newState) => 0;
        public int OnDeviceAdded(string deviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            _onDefaultChanged(flow, role, defaultDeviceId);
            return 0;
        }
    }
}

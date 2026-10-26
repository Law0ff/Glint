using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using TopDock.Interop;

namespace TopDock.Services;

/// <summary>
/// Ekranın üstünden kapsül yüksekliği kadar yer ayırır: büyütülmüş pencereler kapsülün altında başlar,
/// başlık çubukları/sekmeler kapsülün altında kalmaz. Görev çubuğunun kullandığı AppBar mekanizmasıdır.
/// Ayrılan şerit görünmez ve tıklamaları geçirir.
/// </summary>
public sealed class AppBarReservation : IDisposable
{
    const int WS_POPUP = unchecked((int)0x80000000);
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;

    readonly HwndSource _window;
    readonly uint _callbackMessage;
    Native.RECT _bounds;
    bool _registered;

    public AppBarReservation()
    {
        _callbackMessage = Native.RegisterWindowMessage("TopDock.AppBar");
        _window = new HwndSource(new HwndSourceParameters("TopDock AppBar")
        {
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE,
            Width = 1,
            Height = 1,
        });
        Native.SetLayeredWindowAttributes(_window.Handle, 0, 0, Native.LWA_ALPHA); // tamamen görünmez
        _window.AddHook(WndProc);
    }

    /// <summary>Verilen ekranın üstünden <paramref name="heightPx"/> piksellik şerit ayırır.</summary>
    public void Reserve(int left, int top, int width, int heightPx)
    {
        var data = NewData();
        if (!_registered)
        {
            Native.SHAppBarMessage(Native.ABM_NEW, ref data);
            _registered = true;
            Native.ShowWindow(_window.Handle, 4 /* SW_SHOWNOACTIVATE */);
        }

        _bounds = new Native.RECT { Left = left, Top = top, Right = left + width, Bottom = top + heightPx };
        Apply();
    }

    void Apply()
    {
        var data = NewData();
        data.rc = _bounds;
        Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref data);
        // Sistem üst kenarı başka bir çubuk yüzünden kaydırdıysa yüksekliği koru
        data.rc.Bottom = data.rc.Top + (_bounds.Bottom - _bounds.Top);
        Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
        Native.MoveWindow(_window.Handle, data.rc.Left, data.rc.Top,
            data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top, true);
    }

    public void Release()
    {
        if (!_registered) return;
        var data = NewData();
        Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
        _registered = false;
        Native.ShowWindow(_window.Handle, 0 /* SW_HIDE */);
    }

    Native.APPBARDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
        hWnd = _window.Handle,
        uCallbackMessage = _callbackMessage,
        uEdge = Native.ABE_TOP,
    };

    IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Başka bir çubuk veya çözünürlük değişince Windows yeniden konumlandırmamızı ister
        if (_registered && message == _callbackMessage && wParam.ToInt32() == Native.ABN_POSCHANGED)
        {
            Apply();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Release();
        _window.Dispose();
    }
}

using System;
using System.Windows.Threading;
using Glint.Interop;

namespace Glint.Services;

/// <summary>
/// Çevrimiçi kal: Slack, Teams, Discord seni "uzakta" göstermesin. Bu uygulamalar Windows'un "son girdi" süresine
/// bakar (Slack ~10, Teams ~5 dk). Bilgisayara 1 dakikadır dokunulmadıysa görünmez bir tuş (F15) gönderilir;
/// sen kullanırken hiçbir şey gönderilmez, yazdığın şeye karışmaz. Açıkken bilgisayar uykuya da geçmez.
/// Yan etkisi: ekran kendiliğinden kapanmaz ve kilitlenmez.
/// </summary>
public sealed class StayActive
{
    static readonly TimeSpan IdleLimit = TimeSpan.FromSeconds(60);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };

    public StayActive() => _timer.Tick += (_, _) => Nudge();

    public bool Enabled { get; private set; }

    /// <summary>UI iş parçacığından çağrılmalı (uyku engeli o iş parçacığına bağlıdır).</summary>
    public void SetEnabled(bool on)
    {
        if (on == Enabled) return;
        Enabled = on;
        if (on)
        {
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED);
            _timer.Start();
            Nudge();
        }
        else
        {
            _timer.Stop();
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
        }
    }

    void Nudge()
    {
        try
        {
            if (Native.IdleTime() >= IdleLimit) Native.SendHotkey(Native.VK_F15);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }
}

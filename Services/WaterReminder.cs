using System;
using Glint.Models;

namespace Glint.Services;

/// <summary>
/// Su içme hatırlatıcısı. Günlük ihtiyaç kilo × 33 ml (yaygın öneri kilo başına 30–35 ml); 250 ml'lik bardaklara
/// bölünür ve hatırlatmalar 09:00–18:00 arasına eşit aralıklarla yayılır (ilki 09:00'da, sonuncusu 18:00'de).
/// Günün sayacı ayarlarda tutulur, gün değişince sıfırlanır.
/// </summary>
public sealed class WaterReminder
{
    public const int GlassMl = 250;
    const double DefaultWeightKg = 70;
    static readonly TimeSpan DayStart = TimeSpan.FromHours(9);
    static readonly TimeSpan DayEnd = TimeSpan.FromHours(18);

    readonly Func<AppSettings> _settings;
    DateTime _lastGlassAt = DateTime.MinValue;

    public WaterReminder(Func<AppSettings> settings) => _settings = settings;

    /// <summary>İçilen miktar veya hedef değişti.</summary>
    public event Action? Changed;

    /// <summary>Günlük hedef (ml): kilo × 33, 50 ml'ye yuvarlanır, 1,5–4 L arasında tutulur.</summary>
    public static int DailyGoalMl(double? weightKg)
    {
        double kg = weightKg is > 20 and < 300 ? weightKg.Value : DefaultWeightKg;
        return Math.Clamp((int)Math.Round(kg * 33 / 50) * 50, 1500, 4000);
    }

    public static int GlassesFor(int goalMl) => (int)Math.Ceiling(goalMl / (double)GlassMl);

    /// <summary>İki hatırlatma arası süre.</summary>
    public static TimeSpan IntervalFor(int glasses) =>
        glasses <= 1 ? DayEnd - DayStart : (DayEnd - DayStart) / (glasses - 1);

    public bool Enabled => _settings().WaterReminders;
    public int GoalMl => DailyGoalMl(_settings().BodyWeightKg);
    public int TargetGlasses => GlassesFor(GoalMl);
    public int DrunkMl => Glasses * GlassMl;

    public int Glasses
    {
        get
        {
            ResetIfNewDay();
            return _settings().WaterGlasses;
        }
    }

    public void AddGlass(int delta = 1)
    {
        ResetIfNewDay();
        var settings = _settings();
        settings.WaterGlasses = Math.Max(0, settings.WaterGlasses + delta);
        if (delta > 0) _lastGlassAt = DateTime.Now;
        SettingsService.Save(settings);
        Changed?.Invoke();
    }

    /// <summary>Hatırlatmaları aç/kapa (su takibi çalışmaya devam eder).</summary>
    public void SetEnabled(bool on)
    {
        var settings = _settings();
        if (settings.WaterReminders == on) return;
        settings.WaterReminders = on;
        SettingsService.Save(settings);
        Changed?.Invoke();
    }

    /// <summary>Hedef veya ayar değişti (ör. kilo): kartlar yeniden çizilsin.</summary>
    public void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Hatırlatma zamanı geldiyse true döner ve o hatırlatmayı "gösterildi" sayar. Bilgisayar uykudan uyanınca
    /// kaçırılanların hepsi değil, sadece sonuncusu gelir. Günlük hedef tamamsa veya az önce içildiyse sessiz kalır.
    /// </summary>
    public bool TakeDue(DateTime now)
    {
        if (!Enabled) return false;
        ResetIfNewDay();
        var settings = _settings();
        int slot = SlotAt(now);
        if (slot < 0 || slot <= settings.WaterLastSlot) return false;

        settings.WaterLastSlot = slot;
        SettingsService.Save(settings);
        return settings.WaterGlasses < TargetGlasses && now - _lastGlassAt > TimeSpan.FromMinutes(20);
    }

    /// <summary>Sıradaki hatırlatmanın zamanı (bugünküler bittiyse yarın 09:00).</summary>
    public DateTime NextReminder(DateTime now)
    {
        ResetIfNewDay();
        int target = TargetGlasses;
        var interval = IntervalFor(target);
        for (int slot = _settings().WaterLastSlot + 1; slot < target; slot++)
        {
            var at = now.Date + DayStart + interval * slot;
            if (at > now) return at;
        }
        return now.Date.AddDays(1) + DayStart;
    }

    int SlotAt(DateTime now)
    {
        var time = now.TimeOfDay;
        if (time < DayStart || time > DayEnd + TimeSpan.FromMinutes(1)) return -1;
        int target = TargetGlasses;
        int slot = (int)((time - DayStart).Ticks / IntervalFor(target).Ticks);
        return Math.Min(slot, target - 1);
    }

    void ResetIfNewDay()
    {
        var settings = _settings();
        string today = DateTime.Today.ToString("yyyy-MM-dd");
        if (settings.WaterDay == today) return;
        settings.WaterDay = today;
        settings.WaterGlasses = 0;
        settings.WaterLastSlot = -1;
        SettingsService.Save(settings);
    }
}

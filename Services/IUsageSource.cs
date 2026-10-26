using System;

namespace TopDock.Services;

public sealed record UsageWindow(double Percent, DateTimeOffset? ResetsAt);

/// <summary>5 saatlik + haftalık limit gösteren kaynaklar (Claude, ChatGPT/Codex).</summary>
public interface IUsageSource
{
    UsageWindow? Session { get; }
    UsageWindow? Weekly { get; }
    string? Plan { get; }

    /// <summary>Veri alınamadıysa kullanıcıya gösterilecek kısa açıklama.</summary>
    string? Error { get; }

    event Action? Changed;

    /// <summary>Son denemeden bu yana <paramref name="minInterval"/> geçtiyse yeniden çeker.</summary>
    void Refresh(TimeSpan minInterval);
}

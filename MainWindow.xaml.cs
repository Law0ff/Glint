using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using Glint.Interop;
using Glint.Models;
using Glint.Services;
using Glint.Widgets;

namespace Glint;

/// <summary>
/// Ekranın üst ortasındaki ada. Dört hali var:
/// kapalı kapsül → (ses değişince) ses çubuğu → (bildirim gelince) bildirim balonu → (üstüne gelince) açık panel.
/// </summary>
public partial class MainWindow : Window
{
    const double CollapsedWidth = 200, CollapsedHeight = 34, CollapsedRadius = 17;
    const double ExpandedWidth = 900, ExpandedRadius = 28;
    const double ContentWidth = ExpandedWidth - 32; // iç kenar boşlukları hariç
    const double UsageCardWidth = 190, ClockCardWidth = 150, PomodoroCardWidth = 164, MinMediaWidth = 260, CardGap = 10;
    const double WaterCardWidth = 168;
    const double NotifyWidth = 420, NotifyHeight = 64, NotifyRadius = 24;
    const double OsdWidth = 320, OsdHeight = 38, OsdRadius = 19;
    const double UnreadGlowOpacity = 0.85;
    const double VolumePillGap = 10; // ada ile sağdaki ses kapsülü arası

    // Saydam pencere her animasyon karesinde baştan sona yeniden çizilir (ör. müzik çalarken equalizer).
    // Kapsül, balon ve ses göstergesi üstteki 140 px'e sığar; tam boy sadece panel açıkken gerekir.
    const double CompactWindowHeight = 140, FullWindowHeight = 470;

    static readonly Color IslandColor = Color.FromRgb(0x05, 0x05, 0x06);
    static readonly Color[] ClaudeColors = HexColors("#D97757", "#F0A27E", "#C15F3C", "#E8A87C");
    static readonly ImageSource ClaudeIcon = CreateClaudeIcon();

    // CornerRadius doğrudan animasyonlanamadığı için yarıçapı bir double üzerinden canlandırıyoruz.
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(MainWindow),
        new PropertyMetadata(CollapsedRadius, (d, e) => ((MainWindow)d).OnRadiusChanged((double)e.NewValue)));

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    sealed record MenuEntry(string Header, Action? Action);

    /// <summary>
    /// Balonda gösterilecek bildirim. <paramref name="ClearWhenForeground"/> öne gelince "görüldü" sayılır;
    /// <paramref name="DragPath"/> doluysa balon sürüklenip dosya olarak bırakılabilir (ekran görüntüsü).
    /// <paramref name="Drink"/> doluysa balonda tıklanabilir bir bardak çıkar (su hatırlatması: "içtim").
    /// </summary>
    sealed record IslandNotice(string AppId, string Title, string Body, ImageSource? Avatar, ImageSource? Icon,
        Color[] Colors, Action Open, IntPtr ClearWhenForeground, string? DragPath = null, Action? Drink = null);

    static readonly Color[] ScreenshotColors = HexColors("#FFFFFF", "#8E8E93", "#5AC8FA");
    static readonly Color[] AudioColors = HexColors("#5AC8FA", "#0A84FF", "#FFFFFF");
    static readonly Color[] FocusColors = HexColors("#FF6B5E", "#FF9F0A", "#FFD60A");
    static readonly Color[] WaterColors = HexColors("#4FC3F7", "#29B6F6", "#0288D1", "#B3E5FC");
    static readonly ImageSource WaterIcon = CreateWaterIcon();
    static readonly Color[] GitColors = HexColors("#2DA44E", "#3FB950", "#58A6FF", "#FFFFFF");
    static readonly Color[] GitIncomingColors = HexColors("#A371F7", "#8957E5", "#58A6FF");
    static readonly ImageSource GitHubIcon = CreateGitHubIcon();
    const string ReorderFormat = "Glint.DockItem";

    AppSettings _settings;
    readonly ObservableCollection<DockItemView> _items = new();
    readonly MediaService _media;
    readonly PomodoroTimer _pomodoro;
    readonly WaterReminder _water;
    readonly StayActive _stayActive = new();
    readonly DateTime _startedUtc = DateTime.UtcNow;
    readonly AudioService _audio;
    readonly ClaudeEventService _claudeEvents;
    readonly ClaudeSessionWatcher _claudeSessions;
    readonly GitWatcher _git;
    readonly Dictionary<string, DateTime> _recentClaudeNotices = new();
    readonly ClaudeUsageService _claude = new();
    readonly CodexUsageService _codex = new();
    readonly NotificationWatcher _notifications = new();
    readonly WeatherService _weather = new();
    readonly ScreenshotWatcher _screenshots;
    readonly Dictionary<string, ImageSource?> _appIcons = new();
    readonly ObservableCollection<ShelfItemView> _shelf = new();
    readonly List<IslandNotice> _missedDuringFocus = new();
    AppBarReservation? _appBar;

    // Kapalıyken ayarlanan saydamlıkta, açıkken tam siyah; renk animasyonla geçer.
    readonly SolidColorBrush _islandBrush = new(IslandColor);
    Color _collapsedColor = IslandColor;

    readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _intentWatch = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer _hoverWatch = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly DispatcherTimer _shellWatch = new() { Interval = TimeSpan.FromSeconds(1.5) };
    readonly DispatcherTimer _noticeTimer = new();
    readonly DispatcherTimer _osdTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };
    readonly DispatcherTimer _compactDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };

    IntPtr _hwnd, _previousForeground;
    bool _expanded, _notifying, _osdVisible, _glowOnly;
    bool _menuOpen, _dragging, _hiddenForFullscreen, _equalizerRunning;
    IslandNotice? _unreadNotice;
    bool _focusWasActive;
    double _expandedHeight = 324;
    int _outsideTicks, _clockTicks;
    DateTime _peekUntilUtc;

    public AppSettings Settings => _settings;

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsService.Load();
        _media = new MediaService(Dispatcher);
        _audio = new AudioService(Dispatcher);
        _claudeEvents = new ClaudeEventService(Dispatcher);
        _claudeSessions = new ClaudeSessionWatcher(Dispatcher);
        _git = new GitWatcher(Dispatcher);
        _screenshots = new ScreenshotWatcher(Dispatcher);
        _pomodoro = new PomodoroTimer(_settings.FocusMinutes, _settings.BreakMinutes);
        _water = new WaterReminder(() => _settings); // ayarlar yeniden yüklenince de güncel nesneyi kullanır

        Island.Background = _islandBrush;
        ApplyIslandOpacity(_settings.IslandOpacity);

        // Ses kapsülü: adayla aynı siyah, açık panelin sağ kenarının hemen dışında
        var pillBrush = new SolidColorBrush(IslandColor);
        pillBrush.Freeze();
        VolumePillFace.Background = pillBrush;
        VolumePillShadow.Background = pillBrush;
        VolumePillOffset.X = ExpandedWidth / 2 + VolumePillGap + VolumePill.Width / 2;

        AppsList.ItemsSource = _items;
        ShelfList.ItemsSource = _shelf;
        LoadItems();
        LoadShelf();

        MediaCard.Attach(_media);
        PomodoroCard.Attach(_pomodoro);
        WaterCard.Attach(_water);
        WaterCard.RemindersToggled += on =>
        {
            Caption.Text = on ? "Su hatırlatmaları açık" : "Su hatırlatmaları kapalı (takip devam ediyor)";
            ((App)Application.Current).RefreshSettingsWindow();
        };
        ClaudeCard.Attach(_claude);
        ChatGptCard.Attach(_codex);
        SlackCard.Attach(_notifications);
        SlackCard.Opened += Collapse;
        ClockCard.AttachWeather(_weather);
        VolumeBar.Attach(_audio);
        NoteCard.RequestKeyboard = AcquireKeyboard;
        NoteCard.ReleaseKeyboard = ReleaseKeyboard;
        NoteCard.HasKeyboard = () => IsForeground;
        ApplyWidgetLayout();

        _media.Changed += UpdateMini;
        _pomodoro.Tick += UpdateMini;
        _pomodoro.PhaseCompleted += OnPomodoroPhaseCompleted;
        _notifications.Arrived += OnAppNotification;
        _claudeEvents.Received += OnClaudeEvent;
        _claudeSessions.Finished += OnClaudeEvent;
        _claudeSessions.Activity += _git.NoteActivity; // Claude'un çalıştığı repo "çalışılan repo" sayılır
        _git.Event += OnGitEvent;
        _audio.VolumeChanged += OnVolumeChanged;
        _audio.MicChanged += OnMicChanged;
        _audio.OutputDeviceChanged += OnOutputDeviceChanged;
        _screenshots.Captured += OnScreenshotCaptured;

        _clockTimer.Tick += (_, _) => OnClockTick();
        _intentWatch.Tick += (_, _) => OnIntentWatch();
        _hoverWatch.Tick += (_, _) => OnHoverWatch();
        _shellWatch.Tick += (_, _) => OnShellWatch();
        _noticeTimer.Tick += (_, _) => DismissNotice();
        _osdTimer.Tick += (_, _) => HideOsd();
        Toast.GlassClicked += OnGlassClicked;
        _compactDelay.Tick += (_, _) =>
        {
            _compactDelay.Stop();
            if (!_expanded) SetCompactWindow(true);
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        // Farklı ölçekli monitöre geçince WPF pencereyi yeniden boyutlar; ortalamayı tekrar yap.
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow, DispatcherPriority.Background);
        // Başka yere tıklanınca yazma biter ve pencere yeniden "odak almaz" moduna döner.
        Deactivated += (_, _) =>
        {
            NoteCard.EndEditing(restoreFocus: false);
            SetNoActivate(true);
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    // ---------------------------------------------------------------- pencere kurulumu

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            new IntPtr(exStyle | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        PositionWindow();
        UpdateClickThrough();
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateExpandedClip();
        OnClockTick();
        _clockTimer.Start();
        _shellWatch.Start();
        _intentWatch.Start();
        OnShellWatch(); // tam ekran video/oyun açıksa açılış animasyonu onun üstünde oynamasın
        _audio.Start();
        _claudeEvents.Start();
        _claudeSessions.Start();
        _screenshots.Start();
        _git.PollIncoming = _settings.GitIncoming;
        _git.Start();
        UpdateMini();
        UpdateMicButton();
        UpdateNotifyButton();
        _stayActive.SetEnabled(_settings.StayActive);
        UpdateStayActiveButton();
        VolumeBar.Render(animate: false);
        _claude.Refresh(TimeSpan.Zero);
        _codex.Refresh(TimeSpan.Zero);
        _notifications.Refresh();
        _weather.Refresh(TimeSpan.Zero, _settings.WeatherCity);

        // Açılışta kısa bir "merhaba" animasyonu
        if (!SkipIntro) _ = Dispatcher.InvokeAsync(() => Expand(peekSeconds: 2.5), DispatcherPriority.ApplicationIdle);

        await _media.InitAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _appBar?.Dispose(); // ayrılan yeri geri ver
        base.OnClosed(e);
    }

    /// <summary>Uygulama kapanırken çağrılır (ayrılan ekran alanı bırakılsın).</summary>
    public void ReleaseReservedSpace() => _appBar?.Release();

    void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(PositionWindow);

    /// <summary>Ayarlarda seçilen ekran (yoksa veya takılı değilse ana ekran).</summary>
    System.Windows.Forms.Screen TargetScreen() =>
        System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _settings.ScreenDeviceName)
        ?? System.Windows.Forms.Screen.PrimaryScreen
        ?? System.Windows.Forms.Screen.AllScreens[0];

    /// <summary>Pencereyi seçili ekranın en üst ortasına yerleştirir (o ekranın ölçeğiyle, fiziksel piksel hesabıyla).</summary>
    void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        var bounds = TargetScreen().Bounds;
        double scale = Native.ScaleAt(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        int widthPx = (int)Math.Round(Width * scale);
        int x = bounds.Left + (bounds.Width - widthPx) / 2;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, bounds.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        UpdateReservedSpace(bounds, scale);
    }

    void UpdateReservedSpace(System.Drawing.Rectangle bounds, double scale)
    {
        if (!_settings.ReserveSpace)
        {
            _appBar?.Release();
            return;
        }
        try
        {
            _appBar ??= new AppBarReservation();
            _appBar.Reserve(bounds.Left, bounds.Top, bounds.Width, (int)Math.Ceiling(CollapsedHeight * scale));
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    // ---------------------------------------------------------------- klavye (hızlı not)

    /// <summary>Windows'un gerçek ön penceresi biz miyiz? (WPF'in IsActive'i odak almayan pencerede yanıltıcı.)</summary>
    bool IsForeground => _hwnd != IntPtr.Zero && Native.GetForegroundWindow() == _hwnd;

    void SetNoActivate(bool noActivate)
    {
        if (_hwnd == IntPtr.Zero) return;
        long style = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        long updated = noActivate ? style | Native.WS_EX_NOACTIVATE : style & ~Native.WS_EX_NOACTIVATE;
        if (updated != style) Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(updated));
    }

    /// <summary>
    /// Hızlı not için klavyeyi alır. Pencere normalde odak almaz (WS_EX_NOACTIVATE); bu bayrağı geçici kaldırıp
    /// pencereyi öne getiriyoruz.
    /// </summary>
    bool AcquireKeyboard()
    {
        if (IsForeground) return true;
        if (_hwnd == IntPtr.Zero) return false;

        _previousForeground = Native.GetForegroundWindow();
        SetNoActivate(false);
        Native.ForceForeground(_hwnd);
        Activate();

        bool success = IsForeground;
        if (!success)
        {
            SetNoActivate(true);
            App.Log(new InvalidOperationException("Hızlı not: klavye odağı alınamadı"));
        }
        return success;
    }

    /// <summary>Yazma bitince (Esc veya ada kapanınca) odağı önceki uygulamaya geri verir.</summary>
    void ReleaseKeyboard()
    {
        var previous = _previousForeground;
        _previousForeground = IntPtr.Zero;
        SetNoActivate(true);
        if (IsForeground && previous != IntPtr.Zero && previous != _hwnd && Native.IsWindow(previous))
            Native.SetForegroundWindow(previous);
    }

    // ---------------------------------------------------------------- ayarlar

    public void Peek() => Expand(peekSeconds: 3);

    public void ReloadSettings()
    {
        _settings = SettingsService.Load();
        LoadItems();
        ApplySettings();
        Expand(peekSeconds: 2);
        Caption.Text = "Ayarlar yeniden yüklendi";
    }

    /// <summary>Ayarlar penceresinden her değişiklikte çağrılır.</summary>
    public void ApplySettings()
    {
        ApplyIslandOpacity(_settings.IslandOpacity);
        UpdateNotifyButton();
        UpdateClickThrough();
        _stayActive.SetEnabled(_settings.StayActive);
        UpdateStayActiveButton();
        _water.NotifyChanged(); // kilo değişmiş olabilir: hedef yeniden hesaplanır
        _pomodoro.SetDurations(_settings.FocusMinutes, _settings.BreakMinutes);
        _weather.Refresh(TimeSpan.Zero, _settings.WeatherCity);
        ClockCard.ShowWeather = _settings.ShowWeather;
        _git.PollIncoming = _settings.GitIncoming;
        ApplyWidgetLayout();
        PositionWindow(); // ekran seçimi veya "yer ayır" değişmiş olabilir
    }

    /// <summary>Ayarlarda göstermek için: şu an çalışılan repo.</summary>
    public string? ActiveRepoSummary() => _git.ActiveRepoSummary();

    void ApplyIslandOpacity(double opacity)
    {
        opacity = Math.Clamp(opacity, 0.2, 1);
        _collapsedColor = Color.FromArgb((byte)Math.Round(opacity * 255), IslandColor.R, IslandColor.G, IslandColor.B);
        if (!IsPlainCollapsed) return; // kapanırken yeni renge geçecek

        _islandBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _islandBrush.Color = _collapsedColor;
        ShadowLayer.BeginAnimation(OpacityProperty, null);
        ShadowLayer.Opacity = CollapsedShadowOpacity;
    }

    // Opak gölge katmanı saydam kapsülün içinden görünürdü; saydamken gizle.
    double CollapsedShadowOpacity => _collapsedColor.A >= 242 ? 1 : 0;

    bool WidgetVisible(string id) => !_settings.HiddenWidgets.Contains(id);

    /// <summary>
    /// Kartları ayarlardaki görünürlüğe göre iki satıra dizer; boş kalan satır kapanır.
    /// Claude/ChatGPT kartları sabit ve dar; üst satırda yer kalırsa müzik kartı oraya çıkar, alt satır sadece
    /// Slack + not olur. Böylece kartlar paneli gereksiz büyütmez.
    /// </summary>
    void ApplyWidgetLayout()
    {
        var star = new GridLength(1, GridUnitType.Star);
        double fixedRow1 = ClockCardWidth
                           + (WidgetVisible("claude") ? UsageCardWidth + CardGap : 0)
                           + (WidgetVisible("chatgpt") ? UsageCardWidth + CardGap : 0)
                           + (WidgetVisible("pomodoro") ? PomodoroCardWidth + CardGap : 0);
        bool mediaInRow1 = WidgetVisible("media") && ContentWidth - fixedRow1 - CardGap >= MinMediaWidth;
        MoveTo(MediaCard, mediaInRow1 ? Row1Grid : Row2Grid);

        var row1 = new List<(FrameworkElement, GridLength, string?)>
        {
            (ClockCard, new GridLength(ClockCardWidth), null),
            (ClaudeCard, new GridLength(UsageCardWidth), "claude"),
            (ChatGptCard, new GridLength(UsageCardWidth), "chatgpt"),
        };
        if (mediaInRow1) row1.Add((MediaCard, star, "media"));
        row1.Add((PomodoroCard, new GridLength(PomodoroCardWidth), "pomodoro"));
        LayoutRow(Row1Grid, row1.ToArray());

        var row2Cards = new List<(FrameworkElement, GridLength, string?)>();
        if (!mediaInRow1) row2Cards.Add((MediaCard, star, "media"));
        row2Cards.Add((SlackCard, star, "slack"));
        bool row2HasOthers = (!mediaInRow1 && WidgetVisible("media")) || WidgetVisible("slack") || WidgetVisible("note");
        row2Cards.Add((WaterCard, row2HasOthers ? new GridLength(WaterCardWidth) : star, "water"));
        row2Cards.Add((NoteCard, star, "note"));
        bool row2 = LayoutRow(Row2Grid, row2Cards.ToArray());

        Row2Definition.Height = new GridLength(row2 ? 110 : 0);


        // Raf: içinde dosya varken veya dosya sürüklenirken görünür
        bool shelf = _shelf.Count > 0 || _dragging;
        ShelfCard.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
        ShelfRowDefinition.Height = new GridLength(shelf ? 86 : 0);

        _expandedHeight = 14 + 60 + 18 + 106 + (row2 ? 110 : 0) + (shelf ? 86 : 0) + 16;
        ExpandedContent.Height = _expandedHeight;
        if (_expanded)
        {
            Animate(Island, HeightProperty, _expandedHeight, 240, new CubicEase { EasingMode = EasingMode.EaseOut });
            ShowVolumePill(VolumePillEnabled); // yükseklik değişmiş veya ayarlardan açılıp kapanmış olabilir
        }
        UpdateExpandedClip();
    }

    bool VolumePillEnabled => !_settings.HiddenWidgets.Contains("volume");

    /// <summary>Sağdaki ses kapsülü adayla aynı eğriyle ekranın üstünden iner, boyu panelle eşit.</summary>
    void ShowVolumePill(bool show)
    {
        if (!show)
        {
            HideVolumePill();
            return;
        }
        VolumePill.IsHitTestVisible = true;
        Animate(VolumePill, HeightProperty, _expandedHeight, 320, new QuarticEase { EasingMode = EasingMode.EaseOut });
        Animate(VolumePill, OpacityProperty, 1, 200, delayMs: 60);
    }

    void HideVolumePill()
    {
        VolumePill.IsHitTestVisible = false;
        Animate(VolumePill, OpacityProperty, 0, 120);
        Animate(VolumePill, HeightProperty, CollapsedHeight, 240, new CubicEase { EasingMode = EasingMode.EaseInOut });
    }

    static void MoveTo(FrameworkElement element, Grid target)
    {
        if (element.Parent == target) return;
        (element.Parent as Panel)?.Children.Remove(element);
        target.Children.Add(element);
    }

    bool LayoutRow(Grid row, params (FrameworkElement Element, GridLength Width, string? Id)[] cards)
    {
        row.ColumnDefinitions.Clear();
        int column = 0;
        foreach (var (element, width, id) in cards)
        {
            bool visible = id == null || !_settings.HiddenWidgets.Contains(id);
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) continue;

            if (column > 0)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                column++;
            }
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Grid.SetColumn(element, column++);
        }
        return column > 0;
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        Collapse();
        ((App)Application.Current).ShowSettings();
    }

    // ---------------------------------------------------------------- ada şekli ve haller

    /// <summary>Kapalı kapsül, başka hiçbir hal (panel, balon, ses) aktif değil.</summary>
    bool IsPlainCollapsed => !_expanded && !_notifying && !_osdVisible;

    void Morph(double width, double height, double radius, int durationMs, IEasingFunction ease)
    {
        Animate(Island, WidthProperty, width, durationMs, ease);
        Animate(Island, HeightProperty, height, durationMs, ease);
        Animate(this, RadiusProperty, radius, durationMs, ease);
    }

    /// <summary>Balon/ses/panel'den kapalı kapsüle dönüş (ortak animasyon).</summary>
    void MorphToCollapsed(int durationMs)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        Morph(CollapsedWidth, CollapsedHeight, CollapsedRadius, durationMs, ease);
        Animate(CollapsedContent, OpacityProperty, 1, 150, delayMs: durationMs / 2);
        Animate(ShadowLayer, OpacityProperty, CollapsedShadowOpacity, 220);
        _islandBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(_collapsedColor, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });

        SettleGlow(durationMs);
        UpdateEqualizer();
    }

    /// <summary>
    /// Halka dönmeyi bırakır. Görülmemiş bildirim varsa kapsülde sakin renkli halka kalır
    /// (dönmez → boşuna çizim yapılmaz), yoksa söner.
    /// </summary>
    void SettleGlow(int durationMs)
    {
        StopGlowFlow();
        GlowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);
        GlowEffect.BlurRadius = 12;
        if (_unreadNotice != null) SetGlowColors(_unreadNotice.Colors); // son bildirim kendi işlemin olabilir
        Animate(GlowLayer, OpacityProperty, _unreadNotice != null ? UnreadGlowOpacity : 0, durationMs);
    }

    /// <summary>Kapsülün içini (kapalı hal yazıları) gizler ve adayı siyaha boyar: balon/ses/panel için ortak giriş.</summary>
    void LeaveCollapsedLook()
    {
        Animate(CollapsedContent, OpacityProperty, 0, 90);
        Animate(ShadowLayer, OpacityProperty, 1, 200);
        _islandBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(IslandColor, TimeSpan.FromMilliseconds(160)));
    }

    void Expand(double peekSeconds = 0)
    {
        if (_hiddenForFullscreen) return;
        if (peekSeconds > 0) _peekUntilUtc = DateTime.UtcNow.AddSeconds(peekSeconds);
        if (_expanded) return;

        _expanded = true;
        _outsideTicks = 0;
        _compactDelay.Stop();
        SetCompactWindow(false); // pencere yukarıdan sabit, aşağı doğru uzar: ada yerinden oynamaz
        OnClockTick();
        _claude.Refresh(TimeSpan.FromSeconds(60));
        _codex.Refresh(TimeSpan.FromSeconds(60));
        _notifications.Refresh();

        // Balon veya ses göstergesi açıksa doğrudan panele geç
        if (_notifying)
        {
            _notifying = false;
            _noticeTimer.Stop();
            Animate(Toast, OpacityProperty, 0, 90);
            Toast.IsHitTestVisible = false;
            Toast.StopWaves();
        }
        if (_osdVisible)
        {
            _osdVisible = false;
            _osdTimer.Stop();
            Animate(VolumeOsd, OpacityProperty, 0, 90);
        }
        if (_glowOnly)
        {
            _glowOnly = false;
            _noticeTimer.Stop();
        }

        // Panel açılınca görülmemiş bildirim "görüldü" sayılır
        StopGlowFlow();
        Animate(GlowLayer, OpacityProperty, 0, 150);
        if (_unreadNotice?.AppId == NotificationApp.Slack.Id) SlackCard.Flash();
        _unreadNotice = null;

        // Hedefi aşmayan, yumuşakça yavaşlayan eğri: sonda sekme/titreme olmaz.
        Morph(ExpandedWidth, _expandedHeight, ExpandedRadius, 320, new QuarticEase { EasingMode = EasingMode.EaseOut });
        LeaveCollapsedLook();
        Animate(ExpandedContent, OpacityProperty, 1, 220, delayMs: 60);
        ExpandedContent.IsHitTestVisible = true;
        ShowVolumePill(VolumePillEnabled);

        UpdateEqualizer();
        _hoverWatch.Start();
        UpdateClickThrough();
    }

    void Collapse()
    {
        if (!_expanded) return;

        _expanded = false;
        _hoverWatch.Stop();
        UpdateClickThrough();
        NoteCard.EndEditing(restoreFocus: true);
        ExpandedContent.IsHitTestVisible = false;
        DropOverlay.Visibility = Visibility.Collapsed;
        Caption.Text = "";

        Animate(ExpandedContent, OpacityProperty, 0, 110);
        HideVolumePill();
        MorphToCollapsed(260);
        _compactDelay.Start(); // kapanma animasyonu bitince pencereyi alçalt
    }

    /// <summary>Panel kapalıyken pencere alçalır ve panel tamamen gizlenir: görünmez kartlar çizim yapmaz.</summary>
    void SetCompactWindow(bool compact)
    {
        double height = compact ? CompactWindowHeight : FullWindowHeight;
        if (Height != height) Height = height;
        ExpandedContent.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
    }

    static void Animate(IAnimatable target, DependencyProperty property, double to, int durationMs,
        IEasingFunction? ease = null, int delayMs = 0)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = ease,
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
        };
        target.BeginAnimation(property, animation);
    }

    void OnRadiusChanged(double radius)
    {
        if (Island == null) return;
        Island.CornerRadius = new CornerRadius(0, 0, radius, radius);
        UpdateExpandedClip();
        UpdateWaterFlowGeometry();
    }

    void Island_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateExpandedClip();
        UpdateWaterFlowGeometry();
    }

    /// <summary>Açık içeriği adanın o anki şekliyle kırpar (üst köşeler ekran kenarında kaldığı için yukarı taşırılır).</summary>
    void UpdateExpandedClip()
    {
        if (ExpandedClip == null) return;
        double width = Island.ActualWidth, height = Island.ActualHeight, radius = Radius;
        ExpandedClip.Rect = new Rect((ExpandedContent.Width - width) / 2, -radius, width, height + radius);
        ExpandedClip.RadiusX = radius;
        ExpandedClip.RadiusY = radius;
    }

    /// <summary>
    /// Fare imleci adanın (veya açıkken sağdaki ses kapsülünün) üzerinde mi?
    /// Olay kaçırmalarına karşı gerçek imleç konumuna bakar.
    /// </summary>
    bool IsCursorOverIsland(double marginDip = 0) =>
        IsCursorOver(Island, marginDip) || (VolumePill.IsHitTestVisible && IsCursorOver(VolumePill, marginDip));

    bool IsCursorOver(FrameworkElement element, double marginDip)
    {
        if (PresentationSource.FromVisual(element) == null || !Native.GetCursorPos(out var cursor)) return false;
        var topLeft = element.PointToScreen(new Point(0, 0));
        var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        double margin = marginDip * VisualTreeHelper.GetDpi(this).DpiScaleX;
        return cursor.X >= topLeft.X - margin && cursor.X <= bottomRight.X + margin
            && cursor.Y >= topLeft.Y - margin && cursor.Y <= bottomRight.Y + margin;
    }

    // ---------------------------------------------------------------- kapalı kapsül: tıklamaları geçir, niyetle aç

    const int HoverIntentMs = 330, DragIntentMs = 200;
    const int RestRadiusPx = 6;
    bool _clickThrough, _overPill, _buttonWasDown, _clickedUnderPill, _draggedIntoPill;
    int _intentTicks;
    DateTime _restSinceUtc;
    Native.POINT _restAnchor;
    Rect _pillScreenRect;
    IntPtr _wheelHook;
    Native.LowLevelMouseProc? _wheelHookProc;

    /// <summary>
    /// Kapalı kapsül tıklamaları engellemesin: altındaki tarayıcı sekmesine tıklanabilir, sürüklenebilir.
    /// Panel ve bildirim balonu tıklanabilir kalır; kapsül fare üzerinde bir an durunca açılır (OnIntentWatch).
    /// </summary>
    void UpdateClickThrough()
    {
        bool through = _settings.ClickThroughPill && !_expanded && !_notifying;
        if (_hwnd == IntPtr.Zero || through == _clickThrough) return;
        _clickThrough = through;
        long style = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        long updated = through ? style | Native.WS_EX_TRANSPARENT : style & ~Native.WS_EX_TRANSPARENT;
        if (updated != style) Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(updated));
        if (!through) UninstallWheelHook();
    }

    /// <summary>
    /// Kapsülü açma niyeti: fare kapsülün üzerinde ~1/3 sn kıpırdamadan durunca açılır, üzerinden geçerken açılmaz.
    /// Kapsülün altındaki bir şeye tıklandıysa fare oradan çıkana kadar açılmaz; dosya sürüklenirken daha çabuk açılır.
    /// </summary>
    void OnIntentWatch()
    {
        if (_expanded || _notifying || _hiddenForFullscreen || !Native.GetCursorPos(out var cursor))
        {
            LeavePill();
            return;
        }

        // Ucuz ön eleme: imleç kapsülün çevresinde değilse (çoğu zaman) WPF koordinat hesabına hiç girme.
        // Kapsülün ekrandaki yeri saniyede bir tazelenir (ses göstergesi, ekran değişimi).
        if (++_intentTicks % 10 == 0 || _pillScreenRect.IsEmpty) UpdatePillScreenRect();
        if (_pillScreenRect.IsEmpty) return;

        // Fare uzaktayken seyrek bak (saniyede 5), yaklaşınca sık (saniyede 20)
        bool near = cursor.X > _pillScreenRect.Left - 150 && cursor.X < _pillScreenRect.Right + 150
                    && cursor.Y < _pillScreenRect.Bottom + 150;
        var interval = TimeSpan.FromMilliseconds(near ? 50 : 200);
        if (_intentWatch.Interval != interval) _intentWatch.Interval = interval;

        if (cursor.X < _pillScreenRect.Left - 24 || cursor.X > _pillScreenRect.Right + 24
            || cursor.Y > _pillScreenRect.Bottom + 24 || !IsCursorOverIsland())
        {
            LeavePill();
            return;
        }

        var now = DateTime.UtcNow;
        bool buttonDown = (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0;
        UpdatePillScreenRect();
        if (!_overPill)
        {
            _overPill = true;
            _clickedUnderPill = false;
            _draggedIntoPill = buttonDown; // tuş basılı geldiyse dosya/sekme sürükleniyor
            _restAnchor = cursor;
            _restSinceUtc = now;
            InstallWheelHook();
        }
        else if (buttonDown && !_buttonWasDown)
        {
            _clickedUnderPill = true; // kapsülün altındaki sekmeye tıklıyor: açma
        }
        _buttonWasDown = buttonDown;

        if (Math.Abs(cursor.X - _restAnchor.X) > RestRadiusPx || Math.Abs(cursor.Y - _restAnchor.Y) > RestRadiusPx)
        {
            _restAnchor = cursor; // hâlâ hareket ediyor
            _restSinceUtc = now;
            return;
        }
        if (_clickedUnderPill || (buttonDown && !_draggedIntoPill)) return;
        int wait = _draggedIntoPill && buttonDown ? DragIntentMs : HoverIntentMs;
        if ((now - _restSinceUtc).TotalMilliseconds >= wait) Expand();
    }

    void LeavePill()
    {
        if (!_overPill) return;
        _overPill = false;
        UninstallWheelHook();
    }

    void UpdatePillScreenRect()
    {
        if (PresentationSource.FromVisual(Island) == null) return;
        var topLeft = Island.PointToScreen(new Point(0, 0));
        var bottomRight = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        _pillScreenRect = new Rect(topLeft, bottomRight);
    }

    /// <summary>
    /// Tıklamaları geçiren kapsülün üzerinde tekerlekle ses ayarı: fare kapsülün üzerindeyken kısa süreliğine
    /// sadece tekerlek olaylarını yakalar (alttaki sayfa kaymasın), fare çıkınca kanca kaldırılır.
    /// </summary>
    void InstallWheelHook()
    {
        if (_wheelHook != IntPtr.Zero || !_clickThrough || !_settings.WheelVolume) return;
        _wheelHookProc ??= WheelHookProc; // temsilci çöp toplayıcıya gitmesin
        _wheelHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _wheelHookProc, Native.GetModuleHandle(null), 0);
    }

    void UninstallWheelHook()
    {
        if (_wheelHook == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(_wheelHook);
        _wheelHook = IntPtr.Zero;
    }

    IntPtr WheelHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)Native.WM_MOUSEWHEEL && _clickThrough && !_expanded)
        {
            var info = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            if (_pillScreenRect.Contains(info.pt.X, info.pt.Y))
            {
                int delta = (short)(info.mouseData >> 16);
                Dispatcher.BeginInvoke(() => _audio.StepVolume(delta / 120));
                return (IntPtr)1;
            }
        }
        return Native.CallNextHookEx(_wheelHook, nCode, wParam, lParam);
    }

    void OnHoverWatch()
    {
        if (_menuOpen || _dragging || NoteCard.IsEditing || VolumeBar.IsDragging || DateTime.UtcNow < _peekUntilUtc)
        {
            _outsideTicks = 0;
            return;
        }

        if (IsCursorOverIsland(marginDip: 10)) _outsideTicks = 0;
        else if (++_outsideTicks >= 2) Collapse();
    }

    void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        // Balonun üzerindeyken kapanmasın (okuyor olabilirsin); panel açılmaz, tıklayınca ilgili uygulama açılır.
        if (_notifying)
        {
            _noticeTimer.Stop();
            return;
        }
        // Açılma OnIntentWatch'ta: fare kapsülün üzerinde bir an durunca (üzerinden geçerken değil)
    }

    void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_notifying)
        {
            _noticeTimer.Interval = TimeSpan.FromSeconds(2.5);
            _noticeTimer.Start();
        }
    }

    Point _noticeDragStart;

    void Island_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _noticeDragStart = e.GetPosition(this);

    /// <summary>Ekran görüntüsü balonu sürüklenince dosya olarak bırakılır (Slack, Unity, tarayıcı...).</summary>
    void Island_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_notifying || _currentNotice?.DragPath is not { } path || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _noticeDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _noticeTimer.Stop();
        DragFiles(Island, path);
        _unreadNotice = null;
        DismissNotice();
        e.Handled = true;
    }

    /// <summary>Dosyaları sürükle-bırak olarak başlatır (bitene kadar bekler).</summary>
    void DragFiles(DependencyObject source, params string[] paths)
    {
        _dragging = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            _dragging = false;
            _outsideTicks = 0;
        }
    }

    void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_notifying && _currentNotice != null)
        {
            var notice = _currentNotice;
            _unreadNotice = null;
            DismissNotice();
            notice.Open();
            return;
        }
        if (!_expanded) Expand();
    }

    void Island_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Kapalı kapsülün üstünde tekerlek = ses ayarı (açık panelde uygulama listesi kaydırılır)
        if (_expanded || !_settings.WheelVolume) return;
        _audio.StepVolume(e.Delta / 120);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- bildirim balonu

    IslandNotice? _currentNotice;

    void OnAppNotification(AppNotification n)
    {
        if (!_settings.NotificationApps.Contains(n.App.Id)) return;
        if (DateTime.Now - n.Arrived > TimeSpan.FromMinutes(2)) return;

        if (_expanded)
        {
            if (n.App == NotificationApp.Slack) SlackCard.Flash(); // panel açık: kart yanıp söner
            else Caption.Text = $"{n.App.Name}: {n.Title}";
            return;
        }

        Notify(new IslandNotice(n.App.Id, n.Title, n.Body,
            SlackWidget.LoadImage(n.AvatarPath), IconFor(n), n.App.Colors,
            () => OpenAppNotification(n), IntPtr.Zero));
    }

    void OnClaudeEvent(ClaudeEvent e)
    {
        if (!_settings.ClaudeNotifications) return;
        // Zaten Claude'un terminaline bakıyorsan rahatsız etme
        if (e.HostWindow != IntPtr.Zero && Native.GetForegroundWindow() == e.HostWindow) return;

        // Aynı tur hem hook'tan hem kayıt izleyiciden gelebilir: oturum başına bir kez göster
        if (!e.NeedsAttention && e.SessionId != null)
        {
            if (_recentClaudeNotices.TryGetValue(e.SessionId, out var shown) && DateTime.UtcNow - shown < TimeSpan.FromSeconds(20))
                return;
            _recentClaudeNotices[e.SessionId] = DateTime.UtcNow;
        }

        if (_expanded)
        {
            Caption.Text = e.Title;
            return;
        }

        if (e.NeedsAttention) SystemSounds.Asterisk.Play();
        Notify(new IslandNotice("claude", e.Title, e.Body, null, ClaudeIcon, ClaudeColors,
            () => FocusClaudeWindow(e.HostWindow, e.InEditor), e.HostWindow));
    }

    /// <summary>Oturumun penceresini öne getirir; bulunamadıysa açık bir VS Code (eklenti) ya da Windows Terminal.</summary>
    static void FocusClaudeWindow(IntPtr host, bool inEditor)
    {
        if (host != IntPtr.Zero && Native.IsWindow(host))
        {
            Native.ForceForeground(host);
            return;
        }
        var names = inEditor ? ClaudeSessionWatcher.EditorProcesses : new[] { "WindowsTerminal" };
        var window = names.SelectMany(Process.GetProcessesByName).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (window != null) Native.ForceForeground(window.MainWindowHandle);
    }

    /// <summary>Pomodoro odak süresi çalışıyor mu (odak modu).</summary>
    bool FocusActive => _pomodoro.IsRunning && _pomodoro.Phase == PomodoroPhase.Focus;

    /// <summary>Senin kendi yaptığın işlemin sonucu (commit, push, ekran görüntüsü...): "okunmamış" halka bırakmaz.</summary>
    static bool IsOwnAction(string appId) =>
        appId is "git-commit" or "git-push" or "screenshot" or "audio" or "focus" or "water-log";

    void Notify(IslandNotice notice)
    {
        // Odak modu: uygulama bildirimleri sessizce biriktirilir, odak bitince özet gösterilir.
        // Claude Code ve kendi eylemlerinin sonuçları (commit, ekran görüntüsü, kulaklık) yine gösterilir.
        if (_settings.FocusMuteNotifications && FocusActive && notice.AppId != "claude" && !IsOwnAction(notice.AppId))
        {
            _missedDuringFocus.Add(notice);
            return;
        }

        if (!IsOwnAction(notice.AppId)) _unreadNotice = notice;
        if (_hiddenForFullscreen) return; // oyundayken rahatsız etme; halka sonra görünür
        ShowNotice(notice);
    }

    void OnGitEvent(GitEvent e)
    {
        bool incoming = e.Kind == GitEventKind.Incoming;
        if (incoming ? !_settings.GitIncoming : !_settings.GitEffects) return;

        if (_expanded)
        {
            Caption.Text = $"{e.Title}: {e.Body}";
            return;
        }
        string appId = e.Kind switch
        {
            GitEventKind.Commit => "git-commit",
            GitEventKind.Push => "git-push",
            _ => "git-incoming",
        };
        Notify(new IslandNotice(appId, e.Title, e.Body, null, GitHubIcon, incoming ? GitIncomingColors : GitColors,
            () => { if (e.Url != null) OpenPath(e.Url); }, IntPtr.Zero));
    }

    /// <summary>Odak bitti/durdu: kaçırılan bildirimlerin özetini göster.</summary>
    void FlushMissedNotifications()
    {
        if (_missedDuringFocus.Count == 0) return;
        var missed = _missedDuringFocus.ToList();
        _missedDuringFocus.Clear();

        var last = missed[^1];
        string summary = string.Join(" · ", missed.GroupBy(n => n.AppId)
            .Select(g => $"{AppName(g.Key)} {g.Count()}"));
        var notice = new IslandNotice("focus", $"Odaktayken {missed.Count} bildirim geldi", summary,
            last.Avatar, last.Icon, last.Colors, () => Expand(), IntPtr.Zero);

        if (_expanded) Caption.Text = $"{notice.Title}: {summary}";
        else Notify(notice);
    }

    /// <summary>Su vakti balonu; tıklamak "içtim" demek (bardak sayılır).</summary>
    void ShowWaterReminder()
    {
        Notify(new IslandNotice("water", "Su vakti · bir bardak iç",
            $"Bugün {_water.Glasses}/{_water.TargetGlasses} bardak · içince bardağa tıkla",
            null, WaterIcon, WaterColors, () => Expand(), IntPtr.Zero, Drink: DrinkFromNotice));
    }

    /// <summary>Balondaki bardağa tıklandı: bardak dolsun, sonra "içtim" sayılsın (balon yerinde "Afiyet olsun"a döner).</summary>
    async void OnGlassClicked()
    {
        if (_currentNotice?.Drink is not { } drink) return;
        _noticeTimer.Stop();
        _unreadNotice = null;
        await System.Threading.Tasks.Task.Delay(420);
        drink();
    }

    bool _waterFlowing;

    /// <summary>Su hatırlatmasında kapsülün kenarında su akar (balonda da, zil kapalıyken kapsülde de).</summary>
    void UpdateWaterFlow(string appId)
    {
        if (appId is "water" or "water-log") StartWaterFlow();
        else StopWaterFlow();
    }

    void StartWaterFlow()
    {
        if (_waterFlowing) return;
        _waterFlowing = true;
        UpdateWaterFlowGeometry();
        WaterFlowLayer.Visibility = Visibility.Visible;
        Animate(WaterFlowLayer, OpacityProperty, 1, 300);
        // Damlacıklar çizgi boyunca akar (desen 10 kalınlıkta bir tekrar eder: 3 tekrar = kesintisiz döngü), parlak dalga çapraz kayar
        WaterDrops.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty,
            new DoubleAnimation(0, -30, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever });
        WaterShimmer.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, 0.7, TimeSpan.FromSeconds(1.3)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    void StopWaterFlow()
    {
        if (!_waterFlowing) return;
        _waterFlowing = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) =>
        {
            if (_waterFlowing) return; // bu arada yeniden başladıysa dokunma
            WaterDrops.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
            WaterShimmer.BeginAnimation(TranslateTransform.XProperty, null);
            WaterFlowLayer.Visibility = Visibility.Collapsed; // görünmeyen animasyon çizim yaptırmasın
        };
        WaterFlowLayer.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Akış çizgisi adanın o anki şeklini izler: sol üstten aşağı, alt köşeleri dolaşıp sağdan yukarı.</summary>
    void UpdateWaterFlowGeometry()
    {
        if (!_waterFlowing || WaterStream == null) return;
        double w = Island.ActualWidth, h = Island.ActualHeight;
        const double inset = 0.8;
        double r = Math.Min(Radius, Math.Min(h, w / 2));
        if (w <= 0 || h <= 0 || r <= inset) return;

        var arc = new Size(r - inset, r - inset);
        var figure = new PathFigure { StartPoint = new Point(inset, 0) };
        figure.Segments.Add(new LineSegment(new Point(inset, h - r), true));
        figure.Segments.Add(new ArcSegment(new Point(r, h - inset), arc, 0, false, SweepDirection.Counterclockwise, true));
        figure.Segments.Add(new LineSegment(new Point(w - r, h - inset), true));
        figure.Segments.Add(new ArcSegment(new Point(w - inset, h - r), arc, 0, false, SweepDirection.Counterclockwise, true));
        figure.Segments.Add(new LineSegment(new Point(w - inset, 0), true));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        WaterStream.Data = geometry;
        WaterDrops.Data = geometry;
    }

    void DrinkFromNotice()
    {
        _water.AddGlass();
        var culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        Notify(new IslandNotice("water-log", "Afiyet olsun",
            $"Bugün {_water.Glasses}/{_water.TargetGlasses} bardak · " +
            $"{(_water.DrunkMl / 1000.0).ToString("0.0", culture)} / {(_water.GoalMl / 1000.0).ToString("0.0", culture)} L",
            null, WaterIcon, WaterColors, () => Expand(), IntPtr.Zero));
    }

    /// <summary>
    /// Geliştirme: su hatırlatmasını saatini beklemeden göster (Glint.exe --demo-water). --loop ile 9 sn'de bir
    /// 8 kez, sırayla mesajlı balon ve sadece halka. Gerçek sayaca dokunmaz.
    /// </summary>
    public void DemoWaterReminder(int times = 1)
    {
        int shown = 0;
        void ShowOnce()
        {
            if (_expanded) return; // panel açıkken bekle
            bool saved = _settings.ShowNotificationText;
            if (times > 1) _settings.ShowNotificationText = shown % 2 == 0;
            int target = _water.TargetGlasses, next = _water.Glasses + 1;
            Notify(new IslandNotice("water", "Su vakti · bir bardak iç",
                $"Bugün {_water.Glasses}/{target} bardak · içince bardağa tıkla",
                null, WaterIcon, WaterColors, () => Expand(), IntPtr.Zero,
                Drink: () => Notify(new IslandNotice("water-log", "Afiyet olsun", $"Bugün {next}/{target} bardak (deneme, sayılmadı)",
                    null, WaterIcon, WaterColors, () => { }, IntPtr.Zero))));
            _settings.ShowNotificationText = saved;
            shown++;
        }

        ShowOnce();
        if (times <= 1) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        timer.Tick += (_, _) =>
        {
            if (shown >= times) timer.Stop();
            else ShowOnce();
        };
        timer.Start();
    }

    static string AppName(string id) =>
        id == "water" ? "Su hatırlatması" : NotificationApp.All.FirstOrDefault(a => a.Id == id)?.Name ?? id;

    /// <summary>Kapsül, Dynamic Island gibi bildirim balonuna dönüşür; kenarında uygulamanın renklerinde halka döner.</summary>
    void ShowNotice(IslandNotice notice)
    {
        if (!_settings.ShowNotificationText && !_notifying)
        {
            ShowGlowOnly(notice);
            return;
        }

        _currentNotice = notice;
        Toast.Show(notice.Title, notice.Body, notice.Avatar, notice.Icon, glass: notice.Drink != null);
        Toast.IsHitTestVisible = true; // bardak gibi düğmeler tıklanabilsin; diğer tıklamalar adaya geçer
        SetGlowColors(notice.Colors);
        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(notice.AppId switch { "git-commit" => 3.5, "water-log" => 2.5, _ => 5 });
        _noticeTimer.Start();
        PulseGlow(notice.AppId);
        UpdateWaterFlow(notice.AppId);

        if (_notifying)
        {
            // Üst üste bildirim: içerik güncellendi, halkayı bir kez parlat.
            GlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(350)));
            StartGlowFlow(notice.Colors);
            return;
        }

        if (_osdVisible)
        {
            _osdVisible = false;
            _osdTimer.Stop();
            Animate(VolumeOsd, OpacityProperty, 0, 80);
        }
        _notifying = true;
        UpdateClickThrough(); // balon tıklanabilir (bardak, uygulamayı açma)

        Morph(NotifyWidth, NotifyHeight, NotifyRadius, 420, new QuarticEase { EasingMode = EasingMode.EaseOut });
        LeaveCollapsedLook();
        Animate(Toast, OpacityProperty, 1, 240, delayMs: 140);

        GlowEffect.BlurRadius = 22;
        Animate(GlowLayer, OpacityProperty, 1, 260);
        StartGlowFlow(notice.Colors);
        UpdateEqualizer();
    }

    /// <summary>
    /// Mesajlar gizliyken (zil kapalı): balon açılmaz, kimse ekrandan okuyamaz. Kapsül olduğu gibi kalır,
    /// kenarında uygulamanın renklerinde halka döner; sonra görülene kadar sakin renkli halka kalır.
    /// </summary>
    void ShowGlowOnly(IslandNotice notice)
    {
        if (_expanded) return; // panel açık: bildirim zaten görülüyor
        _glowOnly = true;
        SetGlowColors(notice.Colors);
        GlowEffect.BlurRadius = 22;
        PulseGlow(notice.AppId);
        Animate(GlowLayer, OpacityProperty, 1, 260);
        StartGlowFlow(notice.Colors);
        UpdateWaterFlow(notice.AppId);
        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(3);
        _noticeTimer.Start();
    }

    /// <summary>Push: halka iki kez nabız gibi parlar (kutlama efekti); commit: bir kez.</summary>
    void PulseGlow(string appId)
    {
        if (appId is not ("git-push" or "git-commit")) return;
        GlowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(22, 44, TimeSpan.FromMilliseconds(280))
        {
            AutoReverse = true,
            BeginTime = TimeSpan.FromMilliseconds(300),
            RepeatBehavior = new RepeatBehavior(appId == "git-push" ? 2 : 1),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    void DismissNotice()
    {
        _noticeTimer.Stop();
        if (_glowOnly)
        {
            _glowOnly = false;
            if (!_expanded) SettleGlow(320);
            return;
        }
        if (!_notifying) return;
        _notifying = false;
        _currentNotice = null;
        UpdateClickThrough();
        Toast.IsHitTestVisible = false;
        Toast.StopWaves();

        Animate(Toast, OpacityProperty, 0, 120);
        MorphToCollapsed(320);
    }

    void ClearUnread()
    {
        if (_unreadNotice == null) return;
        _unreadNotice = null;
        if (_notifying || _glowOnly) DismissNotice();
        else if (!_expanded) Animate(GlowLayer, OpacityProperty, 0, 300);
    }

    void SetGlowColors(Color[] colors)
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Length; i++)
            stops.Add(new GradientStop(colors[i], colors.Length == 1 ? 0 : (double)i / (colors.Length - 1)));
        GlowGradient.GradientStops = stops;
        GlowEffect.Color = colors[^1];
    }

    void StartGlowFlow(Color[] colors)
    {
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.4)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(spin, 30);
        GlowRotation.BeginAnimation(RotateTransform.AngleProperty, spin);

        // Parıltı rengi uygulamanın renkleri arasında dolaşır
        var glow = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(2.4), RepeatBehavior = RepeatBehavior.Forever };
        for (int i = 0; i <= colors.Length; i++)
            glow.KeyFrames.Add(new LinearColorKeyFrame(colors[i % colors.Length], KeyTime.FromPercent((double)i / colors.Length)));
        Timeline.SetDesiredFrameRate(glow, 30);
        GlowEffect.BeginAnimation(DropShadowEffect.ColorProperty, glow);
    }

    void StopGlowFlow()
    {
        StopWaterFlow();
        GlowRotation.BeginAnimation(RotateTransform.AngleProperty, null);
        GlowEffect.BeginAnimation(DropShadowEffect.ColorProperty, null);
    }

    ImageSource? IconFor(AppNotification n)
    {
        if (n.App == NotificationApp.Slack && SlackWidget.SlackIcon != null) return SlackWidget.SlackIcon;
        if (!_appIcons.TryGetValue(n.Handler, out var icon))
        {
            // Bildirimi gönderen uygulamanın (masaüstü uygulaması veya tarayıcı) Başlat menüsündeki ikonu
            icon = IconService.GetIcon(@"shell:AppsFolder\" + n.Handler, 64);
            _appIcons[n.Handler] = icon;
        }
        return icon;
    }

    static void OpenAppNotification(AppNotification n)
    {
        try
        {
            string target = n.LaunchUri ?? (n.FromBrowser ? n.App.WebUrl : null) ?? @"shell:AppsFolder\" + n.Handler;
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start("explorer.exe", target);
            else
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    // ---------------------------------------------------------------- ekran görüntüsü, kulaklık

    void OnScreenshotCaptured(string path)
    {
        if (!_settings.ShelfScreenshots) return;
        AddToShelf(new[] { path }, announce: false);

        if (_expanded)
        {
            Caption.Text = "Ekran görüntüsü rafa eklendi";
            return;
        }
        Notify(new IslandNotice("screenshot", "Ekran görüntüsü rafta", "Sürükleyip istediğin yere bırak · tıkla: aç",
            SlackWidget.LoadImage(path), GlyphIcon("", Colors.White), ScreenshotColors,
            () => OpenPath(path), IntPtr.Zero, DragPath: path));
    }

    async void OnOutputDeviceChanged(string endpointName)
    {
        if (!_settings.AudioDeviceNotifications) return;

        string name = BluetoothBattery.DeviceName(endpointName);
        bool headphones = BluetoothBattery.LooksLikeHeadphones(endpointName);
        int? battery = await BluetoothBattery.FindAsync(endpointName);

        string body = battery is { } percent ? $"Ses buradan çıkıyor · pil %{percent}" : "Ses artık buradan çıkıyor";
        var icon = GlyphIcon(headphones ? "" : "", Colors.White);
        if (_expanded)
        {
            Caption.Text = $"{name} · {body}";
            return;
        }
        Notify(new IslandNotice("audio", name, body, null, icon, AudioColors, () => { }, IntPtr.Zero));
    }

    /// <summary>Test için (komut satırı: --demo-slack): son Slack mesajını yeni gelmiş gibi gösterir.</summary>
    public void DemoSlackNotification()
    {
        if (_notifications.LatestSlack is { } n)
            Notify(new IslandNotice(n.App.Id, n.Title, n.Body, SlackWidget.LoadImage(n.AvatarPath), IconFor(n),
                n.App.Colors, () => OpenAppNotification(n), IntPtr.Zero));
    }

    /// <summary>Test için (komut satırı: --demo-claude): Claude Code "bitti" bildirimi.</summary>
    public void DemoClaudeNotification() =>
        Notify(new IslandNotice("claude", "Claude bitti · Glint", "Dört özellik eklendi, derleme temiz geçti.",
            null, ClaudeIcon, ClaudeColors, () => { }, IntPtr.Zero));

    // ---------------------------------------------------------------- ses göstergesi ve mikrofon

    void OnVolumeChanged()
    {
        VolumeBar.Render(); // paneldeki dikey çubuk her zaman güncel kalsın
        if (!_settings.VolumeOsd || _expanded || _notifying || _hiddenForFullscreen) return;
        VolumeOsd.ShowVolume(_audio.Volume, _audio.Muted);
        ShowOsd();
    }

    void OnMicChanged()
    {
        UpdateMini();
        UpdateMicButton();
        if (_expanded)
        {
            Caption.Text = _audio.MicMuted ? "Mikrofon kapalı" : "Mikrofon açık";
            return;
        }
        if (_notifying || _hiddenForFullscreen || !_audio.HasMic) return;
        VolumeOsd.ShowMic(_audio.MicMuted);
        ShowOsd();
    }

    void ShowOsd()
    {
        _osdTimer.Stop();
        _osdTimer.Start();
        if (_osdVisible) return;
        _osdVisible = true;

        Morph(OsdWidth, OsdHeight, OsdRadius, 240, new QuarticEase { EasingMode = EasingMode.EaseOut });
        LeaveCollapsedLook();
        Animate(VolumeOsd, OpacityProperty, 1, 140, delayMs: 60);
        UpdateEqualizer();
    }

    void HideOsd()
    {
        _osdTimer.Stop();
        if (!_osdVisible) return;
        _osdVisible = false;

        Animate(VolumeOsd, OpacityProperty, 0, 100);
        MorphToCollapsed(260);
    }

    void NotifyText_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowNotificationText = !_settings.ShowNotificationText;
        SettingsService.Save(_settings);
        UpdateNotifyButton();
        Caption.Text = _settings.ShowNotificationText
            ? "Bildirim mesajları açık"
            : "Bildirim mesajları gizli: sadece renkli halka";
        ((App)Application.Current).RefreshSettingsWindow();
    }

    void UpdateNotifyButton()
    {
        bool on = _settings.ShowNotificationText;
        NotifyGlyph.Text = on ? "" : ""; // zil / üstü çizili zil
        NotifyGlyph.Foreground = (Brush)FindResource(on ? "TextBrush" : "RecordBrush");
        NotifyButton.Tag = on
            ? "Bildirim mesajlarını gizle (sadece renkli halka kalır)"
            : "Bildirim mesajlarını göster";
    }

    void StayActive_Click(object sender, RoutedEventArgs e)
    {
        SetStayActive(!_settings.StayActive);
        Caption.Text = _settings.StayActive
            ? "Çevrimiçi kal açık: Slack, Teams, Discord seni uzakta göstermez"
            : "Çevrimiçi kal kapalı";
    }

    /// <summary>Çevrimiçi kal (panel düğmesi ve tepsi menüsü).</summary>
    public bool StayActiveOn => _settings.StayActive;

    public void SetStayActive(bool on)
    {
        _settings.StayActive = on;
        SettingsService.Save(_settings);
        _stayActive.SetEnabled(on);
        UpdateStayActiveButton();
        ((App)Application.Current).RefreshSettingsWindow();
    }

    void UpdateStayActiveButton()
    {
        bool on = _stayActive.Enabled;
        StayActiveDot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        StayActiveRing.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        StayActiveButton.Tag = on
            ? "Çevrimiçi kal açık · kapatmak için tıkla (açıkken bilgisayar kendiliğinden kilitlenmez)"
            : "Çevrimiçi kal: Slack, Teams, Discord seni uzakta göstermesin";
    }

    /// <summary>Su hatırlatmaları (tepsi menüsü).</summary>
    public bool WaterRemindersOn => _settings.WaterReminders;

    public void SetWaterReminders(bool on)
    {
        _water.SetEnabled(on);
        ((App)Application.Current).RefreshSettingsWindow();
    }

    void Mic_Click(object sender, RoutedEventArgs e) => _audio.ToggleMic();

    void UpdateMicButton()
    {
        MicButton.IsEnabled = _audio.HasMic;
        MicGlyph.Text = _audio.MicMuted ? "" : "";
        MicGlyph.Foreground = (Brush)FindResource(_audio.MicMuted ? "RecordBrush" : "TextBrush");
        MicButton.Tag = !_audio.HasMic ? "Mikrofon bulunamadı"
            : _audio.MicMuted ? "Mikrofonu aç" : "Mikrofonu kapat";
    }

    // ---------------------------------------------------------------- tam ekran & z-sırası

    void OnShellWatch()
    {
        bool fullscreen = _settings.HideInFullscreen && !_demoMode
                          && Native.SHQueryUserNotificationState(out int state) == 0
                          && (state == 2 || state == 3);

        if (fullscreen != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = fullscreen;
            _git.Paused = fullscreen;
            if (fullscreen)
            {
                Collapse();
                DismissNotice();
                HideOsd();
            }
            else if (_unreadNotice != null)
            {
                // Oyundan çıkınca kaçırılan bildirimin halkası görünsün
                SetGlowColors(_unreadNotice.Colors);
                Animate(GlowLayer, OpacityProperty, UnreadGlowOpacity, 300);
            }
            Root.IsHitTestVisible = !fullscreen;
            Animate(Root, OpacityProperty, fullscreen ? 0 : 1, 200);
            UpdateEqualizer();
        }

        // Claude'un terminaline geçtiysen o bildirim görülmüş sayılır
        if (_unreadNotice is { ClearWhenForeground: var host } && host != IntPtr.Zero && Native.GetForegroundWindow() == host)
            ClearUnread();

        // Başka "her zaman üstte" pencereler bizi örtmesin. Menü açıkken dokunma, yoksa menünün üstüne çıkarız.
        if (!fullscreen && !_menuOpen && _hwnd != IntPtr.Zero)
        {
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
    }

    // ---------------------------------------------------------------- saat, widget'lar, mini görünüm

    void OnClockTick()
    {
        var now = DateTime.Now;
        MiniClock.Text = now.ToString("HH:mm");
        _weather.Refresh(TimeSpan.FromMinutes(20), _settings.WeatherCity);

        // Bildirimler: yerel veritabanı, sorgusu ~1 ms. Yeni mesajı kapalıyken de yakalamak için 2 sn'de bir bak.
        if (++_clockTicks % 2 == 0) _notifications.Refresh();

        // Su: sırası gelen hatırlatma. Panel açıkken bekler; açılışta da biraz bekler ki
        // (ör. bilgisayar 09:20'de açılınca) açılış animasyonuyla çakışıp kaybolmasın.
        if (!_expanded && DateTime.UtcNow - _startedUtc > TimeSpan.FromSeconds(45) && _water.TakeDue(now))
            ShowWaterReminder();

        if (_expanded)
        {
            ClockCard.Update(now);
            MediaCard.RenderProgress();
            ClaudeCard.Render();   // "2 sa 13 dk" geri sayımı
            ChatGptCard.Render();
            SlackCard.Render();    // "5 dk önce"
            WaterCard.Render();    // "Sonraki 14:15"

            // Claude/ChatGPT: ağ isteği, dakikada en fazla bir.
            _claude.Refresh(TimeSpan.FromSeconds(60));
            _codex.Refresh(TimeSpan.FromSeconds(60));
        }
    }

    void UpdateMini()
    {
        // Sol: mikrofon kapalıysa kırmızı işaret (öncelikli), yoksa albüm kapağı
        bool micMuted = _audio.HasMic && _audio.MicMuted;
        bool hasArt = _media.HasSession && _media.Thumbnail != null;
        MiniArtBrush.ImageSource = _media.Thumbnail;
        MiniMic.Visibility = micMuted ? Visibility.Visible : Visibility.Collapsed;
        MiniArt.Visibility = hasArt && !micMuted ? Visibility.Visible : Visibility.Collapsed;

        // Odak modu bittiyse (süre doldu, durduruldu veya sıfırlandı) kaçırılanları özetle
        bool focusActive = FocusActive;
        if (_focusWasActive && !focusActive) FlushMissedNotifications();
        _focusWasActive = focusActive;

        bool pomodoroRunning = _pomodoro.IsRunning;
        MiniPomodoro.Visibility = pomodoroRunning ? Visibility.Visible : Visibility.Collapsed;
        if (pomodoroRunning)
        {
            MiniPomodoro.Text = PomodoroTimer.Format(_pomodoro.Remaining);
            MiniPomodoro.Foreground = (Brush)FindResource(
                _pomodoro.Phase == PomodoroPhase.Focus ? "FocusBrush" : "BreakBrush");
        }

        UpdateEqualizer();
    }

    void UpdateEqualizer()
    {
        bool show = !_pomodoro.IsRunning && _media.IsPlaying;
        EqBars.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

        // Görünmüyorsa animasyonu durdur: saydam pencere her karede yeniden çizilir, boşuna CPU harcamayalım.
        bool run = show && IsPlainCollapsed && !_hiddenForFullscreen;
        if (run == _equalizerRunning) return;
        _equalizerRunning = run;

        var bars = new[] { Eq1, Eq2, Eq3 };
        var durations = new[] { 420, 300, 520 };
        for (int i = 0; i < bars.Length; i++)
        {
            if (run)
            {
                var animation = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(durations[i]))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                Timeline.SetDesiredFrameRate(animation, 20); // küçük çubuklarda fark edilmez, çizim üçte bir azalır
                bars[i].BeginAnimation(ScaleTransform.ScaleYProperty, animation);
            }
            else
            {
                bars[i].BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
        }
    }

    void OnPomodoroPhaseCompleted(PomodoroPhase finished)
    {
        SystemSounds.Asterisk.Play();
        Expand(peekSeconds: 5);
        Caption.Text = finished == PomodoroPhase.Focus
            ? "Odak süresi bitti, mola zamanı"
            : "Mola bitti, yeni odak için hazır";
    }

    // ---------------------------------------------------------------- hızlı eylemler

    void Screenshot_Click(object sender, RoutedEventArgs e) =>
        RunAfterCollapse(() => Native.SendHotkey(Native.VK_LWIN, Native.VK_SHIFT, (ushort)'S'));

    void Record_Click(object sender, RoutedEventArgs e) =>
        RunAfterCollapse(() => Native.SendHotkey(Native.VK_LWIN, Native.VK_SHIFT, (ushort)'R'));

    /// <summary>Önce adayı kapatır (görüntüye girmesin), animasyon bitince eylemi çalıştırır.</summary>
    void RunAfterCollapse(Action action)
    {
        Collapse();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    void Action_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string text) Caption.Text = text;
    }

    // ---------------------------------------------------------------- dock öğeleri

    void LoadItems()
    {
        _items.Clear();
        foreach (var item in _settings.Items)
            _items.Add(new DockItemView(item));
    }

    void AddPaths(IEnumerable<string> paths)
    {
        int added = 0;
        string? lastName = null;
        foreach (var path in paths)
        {
            if (_settings.Items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            var item = DockItem.FromPath(path);
            _settings.Items.Add(item);
            _items.Add(new DockItemView(item));
            lastName = item.Name;
            added++;
        }

        if (added == 0)
        {
            Caption.Text = "Zaten dock'ta";
            return;
        }

        SettingsService.Save(_settings);
        Expand(peekSeconds: 2);
        Caption.Text = added == 1 ? $"{lastName} eklendi" : $"{added} öğe eklendi";
        AppsScroller.ScrollToRightEnd();
    }

    void MoveItem(DockItemView item, int delta)
    {
        int from = _items.IndexOf(item), to = from + delta;
        if (from < 0 || to < 0 || to >= _items.Count) return;

        _items.Move(from, to);
        var model = _settings.Items[from];
        _settings.Items.RemoveAt(from);
        _settings.Items.Insert(to, model);
        SettingsService.Save(_settings);
    }

    void RemoveItem(DockItemView item)
    {
        _items.Remove(item);
        _settings.Items.Remove(item.Model);
        SettingsService.Save(_settings);
        Caption.Text = $"{item.Name} kaldırıldı";
    }

    void Launch(DockItemView item)
    {
        try
        {
            Native.AllowSetForegroundWindow(-1); // açılan uygulama öne gelebilsin
            Process.Start(new ProcessStartInfo(item.Model.Path) { UseShellExecute = true });
            Collapse();
        }
        catch (Exception ex)
        {
            Caption.Text = $"Açılamadı: {item.Name}";
            App.Log(ex);
        }
    }

    static void RevealInExplorer(string path)
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\""); }
        catch (Exception ex) { App.Log(ex); }
    }

    void App_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DockItemView item) Launch(item);
    }

    void App_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DockItemView item) return;
        e.Handled = true;

        int index = _items.IndexOf(item);
        ShowMenu((UIElement)sender,
            new MenuEntry("Aç", () => Launch(item)),
            new MenuEntry("Dosya konumunu göster", () => RevealInExplorer(item.Model.Path)),
            null,
            new MenuEntry("Sola taşı", index > 0 ? () => MoveItem(item, -1) : null),
            new MenuEntry("Sağa taşı", index < _items.Count - 1 ? () => MoveItem(item, +1) : null),
            null,
            new MenuEntry("Dock'tan kaldır", () => RemoveItem(item)));
    }

    void App_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DockItemView item) Caption.Text = item.Name;
    }

    void App_MouseLeave(object sender, MouseEventArgs e) => Caption.Text = "";

    void AddButton_Click(object sender, RoutedEventArgs e)
    {
        ShowMenu((UIElement)sender,
            new MenuEntry("Uygulama ekle…", AddAppsFromDialog),
            new MenuEntry("Klasör ekle…", AddFoldersFromDialog),
            null,
            new MenuEntry("İpucu: dosyaları buraya sürükleyebilirsin", null));
    }

    void AddAppsFromDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Dock'a uygulama ekle",
            Filter = "Uygulamalar ve kısayollar|*.exe;*.lnk;*.url|Tüm dosyalar|*.*",
            Multiselect = true,
            DereferenceLinks = false,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        if (RunDialog(() => dialog.ShowDialog(this))) AddPaths(dialog.FileNames);
    }

    void AddFoldersFromDialog()
    {
        var dialog = new OpenFolderDialog { Title = "Dock'a klasör ekle", Multiselect = true };
        if (RunDialog(() => dialog.ShowDialog(this))) AddPaths(dialog.FolderNames);
    }

    /// <summary>Diyalog açıkken ada kapanmasın.</summary>
    bool RunDialog(Func<bool?> show)
    {
        _menuOpen = true;
        try { return show() == true; }
        finally
        {
            _menuOpen = false;
            _outsideTicks = 0;
        }
    }

    void ShowMenu(UIElement target, params MenuEntry?[] entries)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });
                continue;
            }

            var menuItem = new MenuItem { Header = entry.Header, IsEnabled = entry.Action != null };
            var action = entry.Action;
            if (action != null) menuItem.Click += (_, _) => action();
            menu.Items.Add(menuItem);
        }

        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            _outsideTicks = 0;
        };
        _menuOpen = true;
        menu.IsOpen = true;
    }

    void AppsScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        AppsScroller.ScrollToHorizontalOffset(AppsScroller.HorizontalOffset - e.Delta / 2.0);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- dock ikonlarını sürükleyerek sıralama

    Point _appDragStart;
    DockItemView? _appDragCandidate;

    void App_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _appDragStart = e.GetPosition(this);
        _appDragCandidate = (sender as FrameworkElement)?.Tag as DockItemView;
    }

    void App_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_appDragCandidate == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _appDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _appDragCandidate;
        _appDragCandidate = null;
        _dragging = true;
        try
        {
            // Sürükleme sırasında ikonlar canlı yer değiştirir (AppsList_DragOver)
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(ReorderFormat, item), DragDropEffects.Move);
        }
        finally
        {
            _dragging = false;
            _outsideTicks = 0;
            SettingsService.Save(_settings);
        }
    }

    void AppsList_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(ReorderFormat) is not DockItemView dragged) return; // dosya: ada halleder
        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        // İmlecin altındaki ikonu bul, sürüklenen ikonu onun yerine taşı
        if (e.OriginalSource is not DependencyObject hit) return;
        var target = FindAncestorTag<DockItemView>(hit);
        if (target == null || ReferenceEquals(target, dragged)) return;

        int from = _items.IndexOf(dragged), to = _items.IndexOf(target);
        if (from < 0 || to < 0) return;
        _items.Move(from, to);
        _settings.Items.RemoveAt(from);
        _settings.Items.Insert(to, dragged.Model);
    }

    void AppsList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat)) e.Handled = true;
    }

    static T? FindAncestorTag<T>(DependencyObject element) where T : class
    {
        for (var current = element; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { Tag: T tag }) return tag;
        }
        return null;
    }

    // ---------------------------------------------------------------- raf

    void LoadShelf()
    {
        _shelf.Clear();
        foreach (var path in _settings.ShelfItems)
        {
            var item = new ShelfItemView(path);
            if (item.Exists) _shelf.Add(item);
        }
    }

    void AddToShelf(IEnumerable<string> paths, bool announce = true)
    {
        int added = 0;
        foreach (var path in paths)
        {
            if (_settings.ShelfItems.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) continue;
            _settings.ShelfItems.Add(path);
            _shelf.Add(new ShelfItemView(path));
            added++;
        }
        if (added == 0) return;

        SettingsService.Save(_settings);
        ApplyWidgetLayout();
        ShelfScroller.ScrollToRightEnd();
        if (announce)
        {
            Expand(peekSeconds: 2);
            Caption.Text = added == 1 ? "Rafa eklendi" : $"{added} dosya rafa eklendi";
        }
    }

    void RemoveFromShelf(ShelfItemView item)
    {
        _shelf.Remove(item);
        _settings.ShelfItems.RemoveAll(p => string.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase));
        SettingsService.Save(_settings);
        ApplyWidgetLayout();
    }

    Point _shelfDragStart;
    ShelfItemView? _shelfDragCandidate;

    void Shelf_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _shelfDragStart = e.GetPosition(this);
        _shelfDragCandidate = (sender as FrameworkElement)?.Tag as ShelfItemView;
    }

    void Shelf_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_shelfDragCandidate == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _shelfDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _shelfDragCandidate;
        _shelfDragCandidate = null;
        DragFiles((DependencyObject)sender, item.Path);
    }

    void Shelf_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ShelfItemView item) OpenPath(item.Path);
    }

    void Shelf_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ShelfItemView item) Caption.Text = $"{item.Name} · sürükle ya da tıkla";
    }

    void Shelf_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ShelfItemView item) return;
        e.Handled = true;
        ShowMenu((UIElement)sender,
            new MenuEntry("Aç", () => OpenPath(item.Path)),
            new MenuEntry("Dosya konumunu göster", () => RevealInExplorer(item.Path)),
            new MenuEntry("Yolu kopyala", () => Clipboard.SetText(item.Path)),
            null,
            new MenuEntry("Raftan kaldır", () => RemoveFromShelf(item)));
    }

    void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        _shelf.Clear();
        _settings.ShelfItems.Clear();
        SettingsService.Save(_settings);
        ApplyWidgetLayout();
        Caption.Text = "Raf temizlendi";
    }

    void ShelfScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ShelfScroller.ScrollToHorizontalOffset(ShelfScroller.HorizontalOffset - e.Delta / 2.0);
        e.Handled = true;
    }

    static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }

    // ---------------------------------------------------------------- dışarıdan dosya sürükle-bırak

    void Island_DragEnter(object sender, DragEventArgs e) => HandleDrag(e);
    void Island_DragOver(object sender, DragEventArgs e) => HandleDrag(e);

    /// <summary>Bırakma noktası sağ yarıdaysa raf, sol yarıdaysa dock.</summary>
    bool IsOverShelfZone(DragEventArgs e) => e.GetPosition(ExpandedContent).X > ExpandedContent.ActualWidth / 2;

    void HandleDrag(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat))
        {
            e.Effects = DragDropEffects.Move; // ikon sıralaması: AppsList halleder
            e.Handled = true;
            return;
        }

        bool hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = !hasFiles ? DragDropEffects.None
            : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link
            : DragDropEffects.Copy;
        e.Handled = true;
        if (!hasFiles) return;

        if (!_dragging)
        {
            _dragging = true;
            ApplyWidgetLayout(); // raf satırını göster
        }
        if (!_expanded) Expand();
        DropOverlay.Visibility = Visibility.Visible;

        bool shelf = IsOverShelfZone(e);
        ShelfDropFrame.Stroke = shelf ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        DockDropFrame.Stroke = !shelf ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    }

    void Island_DragLeave(object sender, DragEventArgs e)
    {
        // Çocuk elemanlar arasında gezerken de tetiklenir; DragOver hemen geri açar.
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!IsCursorOverIsland())
        {
            _dragging = false;
            ApplyWidgetLayout();
        }
    }

    void Island_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat)) return;

        bool toShelf = IsOverShelfZone(e);
        _dragging = false;
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            if (toShelf) AddToShelf(paths);
            else AddPaths(paths);
        }
        ApplyWidgetLayout();
        e.Handled = true;
    }

    // ---------------------------------------------------------------- yardımcılar

    static Color[] HexColors(params string[] hex) =>
        hex.Select(h => (Color)ColorConverter.ConvertFromString(h)).ToArray();

    /// <summary>Segoe Fluent ikon karakterinden resim üretir (balon ikonu olarak).</summary>
    static ImageSource GlyphIcon(string glyph, Color color)
    {
        var typeface = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var text = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, 32, Brushes.White, 1.0);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var image = new DrawingImage(new GeometryDrawing(brush, null, text.BuildGeometry(new Point(0, 0))));
        image.Freeze();
        return image;
    }

    /// <summary>GitHub işareti (Octicons "mark-github", MIT lisanslı) — git bildirimlerinin ikonu.</summary>
    static ImageSource CreateGitHubIcon()
    {
        var geometry = Geometry.Parse(
            "M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94" +
            "-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07" +
            "-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27" +
            ".68 0 1.36.09 2 .27 1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95" +
            ".29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.013 8.013 0 0016 8c0-4.42-3.58-8-8-8z");
        var image = new DrawingImage(new GeometryDrawing(Brushes.White, null, geometry));
        image.Freeze();
        return image;
    }

    /// <summary>Su damlası — su hatırlatmasının ikonu.</summary>
    static ImageSource CreateWaterIcon()
    {
        var geometry = Geometry.Parse("M12,1 C12,1 3,11.5 3,16 A9,9 0 0 0 21,16 C21,11.5 12,1 12,1 Z");
        var brush = new LinearGradientBrush(Color.FromRgb(0x81, 0xD4, 0xFA), Color.FromRgb(0x02, 0x88, 0xD1), 90);
        brush.Freeze();
        var image = new DrawingImage(new GeometryDrawing(brush, null, geometry));
        image.Freeze();
        return image;
    }

    /// <summary>Claude kıvılcımı (turuncu yıldız) — bildirim balonunun ikonu.</summary>
    static ImageSource CreateClaudeIcon()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x57)), 2.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        var drawing = new GeometryDrawing(null, pen, Geometry.Parse("M7,0 L7,14 M0,7 L14,7 M2,2 L12,12 M12,2 L2,12"));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}

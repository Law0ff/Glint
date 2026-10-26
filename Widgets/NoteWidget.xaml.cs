using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TopDock.Services;

namespace TopDock.Widgets;

/// <summary>Tek sayfalık hızlı not; %AppData%\TopDock\note.txt dosyasına otomatik kaydedilir.</summary>
public partial class NoteWidget : UserControl
{
    static readonly string FilePath = Path.Combine(SettingsService.Folder, "note.txt");
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    bool _dirty;

    public NoteWidget()
    {
        InitializeComponent();

        try
        {
            if (File.Exists(FilePath)) NoteBox.Text = File.ReadAllText(FilePath);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        UpdatePlaceholder();

        NoteBox.TextChanged += (_, _) =>
        {
            UpdatePlaceholder();
            _dirty = true;
            StatusText.Text = "";
            _saveTimer.Stop();
            _saveTimer.Start();
        };
        _saveTimer.Tick += (_, _) => Save();

        NoteBox.PreviewMouseLeftButtonDown += OnNoteMouseDown;
        NoteBox.LostKeyboardFocus += (_, _) => Save();
        NoteBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            EndEditing(restoreFocus: true);
            e.Handled = true;
        };
    }

    /// <summary>Dock penceresi normalde odak almaz; ana pencere burada klavyeyi bilerek alır. Başarılıysa true.</summary>
    public Func<bool>? RequestKeyboard { get; set; }

    /// <summary>Klavyeyi bırakır ve odağı önceki uygulamaya geri verir.</summary>
    public Action? ReleaseKeyboard { get; set; }

    /// <summary>
    /// Pencere gerçekten Windows'un ön penceresi mi? WPF'in IsActive'i burada güvenilmez: odak almayan pencerede
    /// tıklama sonrası WPF kendini "aktif" sanabiliyor ama tuşlar hâlâ başka uygulamaya gidiyor.
    /// </summary>
    public Func<bool>? HasKeyboard { get; set; }

    /// <summary>Gerçekten yazılıyor mu? Pencere önde değilse tuşlar buraya gelmez, o yüzden yazılıyor sayılmaz.</summary>
    public bool IsEditing => NoteBox.IsKeyboardFocusWithin && HasKeyboard?.Invoke() == true;

    void OnNoteMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (HasKeyboard?.Invoke() == true) return;

        if (RequestKeyboard?.Invoke() == true)
        {
            // Pencere öne geldi; imleci tıklanan yere TextBox kendisi koyar, odağı garantiye al.
            Dispatcher.BeginInvoke(() => NoteBox.Focus(), DispatcherPriority.Input);
        }
        else
        {
            StatusText.Text = "klavye alınamadı, tekrar tıkla";
            e.Handled = true; // odak sahte yere gitmesin
        }
    }

    public void EndEditing(bool restoreFocus)
    {
        bool wasEditing = NoteBox.IsKeyboardFocusWithin;
        if (wasEditing) Keyboard.ClearFocus();
        Save();
        if (wasEditing && restoreFocus) ReleaseKeyboard?.Invoke();
    }

    void UpdatePlaceholder() =>
        Placeholder.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void Save()
    {
        _saveTimer.Stop();
        if (!_dirty) return;
        try
        {
            Directory.CreateDirectory(SettingsService.Folder);
            File.WriteAllText(FilePath, NoteBox.Text);
            _dirty = false;
            StatusText.Text = "kaydedildi";
        }
        catch (Exception ex)
        {
            StatusText.Text = "kaydedilemedi";
            App.Log(ex);
        }
    }
}

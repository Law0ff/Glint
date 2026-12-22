<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="Assets/wordmark-dark.png">
    <img src="Assets/wordmark-light.png" width="360" alt="Glint">
  </picture>
</h1>

<p align="center">
  <a href="Assets/glint-promo.mp4"><img src="Assets/preview.gif" width="720" alt="Hovering the pill opens the Glint panel; dragging a file onto it offers the dock or the shelf"></a><br>
  <sub><a href="Assets/glint-promo.mp4">▶ Watch the full promo video (76 s)</a></sub>
</p>

**A Dynamic Island–style dock for Windows.** Glint lives at the top-center of your screen as a small black pill.
Hover it and it expands into a panel with your apps and widgets; when something happens — a Slack message,
Claude Code finishing a task, a git push, your headphones connecting — it morphs into a notification balloon
with an animated ring in the app's colors.

Inspired by [CoolDock](https://cooldock.app/) for macOS. Built with C# / WPF on .NET 9, no third-party packages.

> 🇹🇷 Türkçe açıklama aşağıda: [Türkçe](#türkçe)

---

## Features

**The island**
- **Compact pill:** clock, album art + equalizer of what's playing, Pomodoro countdown, red mic-muted indicator, and a colored ring while you have an unseen notification.
- **Expanded panel** on hover — smooth, overshoot-free morph; content is clipped to the island's shape so nothing jitters.
- **Notification balloons** with an animated, app-colored glow ring. Hover to keep it open, click to jump to the source.
- **Volume OSD:** the pill turns into a volume bar when the volume changes. Scroll on the pill to change volume.
- A vertical **volume slider** slides down next to the panel when it's open.

**Panel**
- **Dock:** pin apps, folders and shortcuts by drag & drop; reorder by dragging; right-click for more.
- **Shelf:** drop files to hold them temporarily, then drag them out anywhere. New screenshots (Win+Shift+S) land on the shelf automatically, and the screenshot balloon itself is draggable.
- **Widgets:** clock + weather · Claude usage (5-hour and weekly limits) · ChatGPT/Codex usage · now playing with progress bar and seek (Spotify, YouTube, any app with media controls) · Pomodoro · last Slack message · quick note.
- **Quick actions:** mic mute, screenshot, screen recording.

**Notifications**
- **Claude Code:** a balloon when Claude finishes a turn — in *every* session on the machine (terminal and VS Code), detected automatically. It stays quiet if you're already looking at that terminal; clicking it focuses the right window. Optional hooks add "needs permission" alerts.
- **Apps:** Slack, WhatsApp, Discord, Teams, Telegram, Mail — desktop apps *and* their web versions in the browser.
- **Git / GitHub:** a celebration effect when you commit or push (any repo, any tool), and a balloon when someone pushes new commits to the branch you're working on.
- **Audio devices:** headphones/speakers connected, with Bluetooth battery level.
- **Focus mode:** during a Pomodoro focus session app notifications are held back and summarized when it ends.
- **Water reminder:** your daily goal is calculated from your weight (33 ml per kg) and split into 250 ml glasses, with reminders spread evenly between 09:00 and 18:00. Water flows around the pill; click the glass in the balloon when you drink, and the panel card shows today's progress. The bell on the card (or the tray menu) turns reminders off while tracking keeps working.
- **Hide message text:** one click on the bell in the panel and no balloon opens — nobody can read your messages over your shoulder or on a screen share. The pill just glows in the app's colors.

**Quality of life**
- **Stays out of your way:** clicks pass through the closed pill, so browser tabs under it stay clickable and draggable. Rest the mouse on the pill for a moment to open it; just passing over doesn't. The mouse wheel over the pill still changes the volume.
- Hides itself in fullscreen games and videos · multi-monitor (pick the screen) · optional "reserve space" so maximized windows start below the pill · settings window · tray icon · start with Windows.
- **Lightweight:** idle it uses well under 1% of a single CPU core, about 2% while music is playing. The panel isn't drawn at all while it's closed, and background checks are tiny (the notification check takes under a millisecond).

## Privacy & how it works

Everything runs locally. There is no telemetry and no account.

| What | How |
|---|---|
| App notifications | Read from Windows' local notification database. No Slack/WhatsApp tokens needed — only messages that showed a Windows notification appear. |
| Claude Code sessions | Watches the local session transcripts in `~/.claude/projects`. Optional hooks can be added from the settings window. |
| Claude usage | Uses your local Claude Code login (`~/.claude/.credentials.json`) to call the same usage endpoint Claude Code's `/usage` uses. The token is only sent to `api.anthropic.com` and is never refreshed or modified. |
| ChatGPT/Codex usage | Uses the Codex CLI login (`~/.codex/auth.json`) the same way. |
| Git | Reads `.git/logs` (reflog). For incoming commits it runs `git ls-remote` and, if something is new, `git fetch` for the current branch of the repo you're working in — like GitHub Desktop's background fetch. It never touches your working files and never opens a credentials prompt. |
| Weather | [Open-Meteo](https://open-meteo.com/) with coordinates rounded to ~1 km (Windows location or a city you choose). |

> ⚠️ The Claude and ChatGPT usage endpoints are **unofficial and undocumented**. They can change or stop working at any time.

Settings, dock items, the shelf and your note are stored in `%AppData%\Glint`.

## Install

Download **`Glint-Setup-<version>.exe`** from [Releases](https://github.com/Law0ff/Glint/releases/latest) and run it.
No admin rights and no .NET installation needed. It installs to `%LocalAppData%\Programs\Glint`, adds a Start menu
shortcut and can start Glint with Windows. Run a newer setup to update; uninstall from **Settings → Apps**
(your settings in `%AppData%\Glint` are kept).

> The installer isn't code-signed yet, so Windows SmartScreen may say "Windows protected your PC".
> Click **More info → Run anyway**.

Open **Settings** from the tray icon or the ⚙ button in the panel.

**Requirements:** Windows 10 (version 2004 / build 19041) or Windows 11, x64. `git` on PATH for the GitHub features.
Optional: Claude Code and/or Codex CLI for the usage widgets.

## Development

Building needs the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/Law0ff/Glint.git
cd Glint
powershell -ExecutionPolicy Bypass -File install.ps1          # build and install this copy
powershell -ExecutionPolicy Bypass -File build-installer.ps1  # build Glint-Setup-<version>.exe (needs Inno Setup 6)
```

```powershell
dotnet build
dotnet run
```

Useful flags: `--settings` (open settings), `--demo` (play a scripted showcase with sample content),
`--demo-slack`, `--demo-claude`. `record-demo.ps1` records the showcase with ffmpeg.

```
Glint/
├─ MainWindow.xaml(.cs)   the island: states, animations, dock, shelf, notifications
├─ MainWindow.Demo.cs     scripted showcase (--demo)
├─ SettingsWindow.xaml    settings UI
├─ Services/              audio, media, notifications, Claude/Codex usage, Claude sessions, git, weather…
├─ Widgets/               panel cards (clock, usage, media, Pomodoro, Slack, note, volume…)
├─ Interop/               Win32 / Core Audio / SQLite (winsqlite3) P/Invoke
└─ PLAN.md                roadmap (Turkish)
```

Code comments are in Turkish. Contributions and issues are welcome.

## Disclaimer

Glint is an independent project. It is not affiliated with or endorsed by Anthropic, OpenAI, Slack, GitHub,
Spotify, Microsoft or CoolDock. All trademarks belong to their respective owners.

## License

[Apache License 2.0](LICENSE)

---

## Türkçe

**Windows için Dynamic Island tarzı bir dock.** Glint ekranın üst ortasında küçük siyah bir kapsül olarak durur.
Üstüne gelince uygulamaların ve widget'ların olduğu bir panele dönüşür; bir şey olduğunda — Slack mesajı,
Claude Code'un işi bitirmesi, git push, kulaklığın bağlanması — uygulamanın renklerinde dönen bir halkayla
bildirim balonuna dönüşür. macOS'taki [CoolDock](https://cooldock.app/)'tan ilham alındı.

▶ [Tanıtım videosunu izle (76 sn)](Assets/glint-promo.mp4)

### Özellikler
- **Kapsül:** saat, çalan şarkının kapağı ve equalizer, Pomodoro geri sayımı, mikrofon kapalı işareti, okunmamış bildirim halkası.
- **Panel:** sürükle-bırakla uygulama/klasör ekleme ve sıralama · dosya **rafı** (ekran görüntüleri otomatik rafa düşer, balon sürüklenebilir) · saat ve hava durumu · Claude ve ChatGPT/Codex kullanım limitleri · ilerleme çubuklu müzik kartı · Pomodoro · son Slack mesajı · hızlı not · panelin yanında dikey ses çubuğu.
- **Bildirimler:** Slack, WhatsApp, Discord, Teams, Telegram, Mail (masaüstü ve web sürümleri) · bilgisayardaki tüm Claude Code oturumları (terminal ve VS Code) · commit/push efekti ve çalıştığın repoya GitHub'dan gelen commit'ler · kulaklık bağlanınca (Bluetooth pil yüzdesiyle).
- **Odak modu:** Pomodoro odak süresinde bildirimler susar, bitince özet gelir.
- **Su hatırlatıcı:** günlük ihtiyaç kilondan hesaplanır (kilo başına 33 ml), 250 ml'lik bardaklara bölünür ve hatırlatmalar 09:00–18:00 arasına eşit yayılır. Kapsülün kenarında su akar; içince balondaki bardağa tıkla, paneldeki kart günün ilerlemesini gösterir. Karttaki zil (veya tepsi menüsü) hatırlatmaları kapatır, takip devam eder.
- **Mesajları gizle:** paneldeki zile bir tık; balon açılmaz, mesajların ekranda (ekran paylaşımında bile) görünmez. Kapsül sadece uygulamanın renklerinde parlar.
- **Yolunu kesmez:** kapalı kapsül tıklamaları engellemez; altındaki tarayıcı sekmelerine tıklayıp sürükleyebilirsin. Açmak için fareyi üstünde bir an beklet, üzerinden geçerken açılmaz. Tekerlekle ses ayarı yine çalışır.
- **Diğer:** ses göstergesi ve kapsülde tekerlekle ses ayarı · tam ekran oyun/videoda gizlenme · çoklu monitör · ekranın üstünden yer ayırma · ayarlar penceresi · Windows ile başlatma.
- **Hafif:** boşta tek bir işlemci çekirdeğinin %1'inden çok daha azını, müzik çalarken %2 civarını kullanır. Panel kapalıyken hiç çizilmez; arka plan kontrolleri çok küçüktür (bildirim kontrolü bir milisaniyeden kısa sürer).

### Gizlilik
Her şey bilgisayarında çalışır; telemetri ve hesap yok. Bildirimler Windows'un yerel bildirim kaydından okunur
(Slack/WhatsApp token'ı gerekmez). Claude ve ChatGPT kullanımı, Claude Code ve Codex CLI'ın yerel girişini
kullanır; bu uç noktalar **resmi olarak belgelenmemiştir** ve değişebilir. Git özellikleri `.git/logs` okur ve
gelen commit'ler için çalıştığın dalda `git fetch` yapar; çalışma dosyalarına dokunmaz.

### Kurulum
[Releases](https://github.com/Law0ff/Glint/releases/latest) sayfasından **`Glint-Setup-<sürüm>.exe`** dosyasını indirip çalıştır.
Yönetici izni ve .NET kurulumu gerekmez; `%LocalAppData%\Programs\Glint` klasörüne kurar, Başlat menüsüne ekler ve
istersen Windows ile başlatır. Güncellemek için yeni sürümün kurulumunu çalıştır; kaldırmak için **Ayarlar → Uygulamalar**
(ayarların `%AppData%\Glint` içinde kalır).

> Yükleyici henüz imzalı değil; Windows SmartScreen "Windows bilgisayarınızı korudu" diyebilir.
> **Ek bilgi → Yine de çalıştır**'a tıkla.

Gerekenler: Windows 10 (19041+) veya 11, x64; GitHub özellikleri için `git`.
Kaynaktan derlemek için .NET 9 SDK: `install.ps1` bu kopyayı kurar, `build-installer.ps1` yükleyiciyi üretir (Inno Setup 6 gerekir).

### Lisans
[Apache 2.0](LICENSE)

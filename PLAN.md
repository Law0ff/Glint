# Glint: Yol Haritası

CoolDock (macOS) benzeri, Windows için ekranın **üst ortasında** duran "ada" (Dynamic Island tarzı) dock.
Teknoloji: C# + WPF (.NET 9), ek NuGet paketi yok.

## Faz 1: MVP ✅
- [x] Üst ortada siyah kapsül; üstüne gelince yaylı animasyonla açılır, fare çıkınca kapanır
- [x] Saydam pencere: kapsül dışındaki alana tıklama alttaki pencereye geçer
- [x] Odak çalmaz (tıklayınca aktif pencere değişmez), Alt+Tab'da görünmez
- [x] Uygulama/klasör kısayolları: sürükle-bırak, "+" menüsü, sağ tık ile taşı/kaldır/konumu göster
- [x] Widget'lar: saat/tarih, CPU/RAM, çalan medya (kapak + kontrol), Pomodoro (25/5)
- [x] Kapalı halde: saat, albüm kapağı, equalizer veya Pomodoro geri sayımı
- [x] Tam ekran oyun/videoda kendini gizler
- [x] Tepsi ikonu: Windows ile başlat, ayarlar klasörü, yeniden yükle, çıkış
- [x] Ayarlar: `%AppData%\Glint\settings.json`
- [x] Claude kullanım kartı: 5 saatlik + haftalık limit, sıfırlanma zamanı (Claude Code oturumunu kullanır; belgelenmemiş uç nokta)
- [x] Slack kartı: son Slack bildirimi (Windows bildirim veritabanından; token gerekmez)
- [x] Saydamlık ayarı (tepsi menüsü → Saydamlık), daha hızlı aç/kapa animasyonu
- [x] Açıkken tam siyah; sekmesiz/titremesiz animasyon (içerik sabit, ada şekliyle kırpılıyor)
- [x] ChatGPT (Codex) limit kartı: `codex login` gerekir (~/.codex/auth.json veya oturum kayıtları)
- [x] Saatin altında hava durumu (Windows konumu + Open-Meteo; ayarlarda `weatherCity` ile şehir sabitlenebilir)
- [x] Hızlı not kartı (`%AppData%\Glint\note.txt`)
- [x] Ekran görüntüsü (Win+Shift+S) ve ekran kaydı (Win+Shift+R) butonları
- [x] CPU/RAM kartı kaldırıldı
- [x] Slack bildirimi: kapsül bildirim balonuna dönüşür, Slack renklerinde dönen halka; okunana kadar kapsülde renkli halka
  (test: `Glint.exe --demo-slack`)

## Faz 2: Kullanılabilirlik
- [x] Ayarlar penceresi (kartları aç/kapa, saydamlık, bildirim uygulamaları, ses, Pomodoro, hava durumu şehri)
- [x] Claude Code bildirimleri: hook ile "bitti / onay bekliyor" balonu, tıklayınca terminal öne gelir
- [x] Diğer uygulama bildirimleri: WhatsApp, Discord, Teams, Telegram, Mail (masaüstü + web sürümleri)
- [x] Ses göstergesi (kapsül ses çubuğuna dönüşür), kapsülde tekerlekle ses, mikrofon butonu + kapalı işareti
- [x] Ayarlar penceresinde koyu kaydırma çubuğu
- [x] Sürükleyerek sıralama (uygulama ikonları)
- [x] "Yer ayır" modu: ekranın üstünden kapsül kadar yer ayırır (AppBar)
- [x] Çoklu monitör: hangi ekranda duracağını seçme
- [x] Raf: dosyaları geçici bırakıp sürükleyerek çıkarma; ekran görüntüleri otomatik rafa + sürüklenebilir balon
- [x] Kulaklık/hoparlör bağlanınca bildirim (Bluetooth pil yüzdesiyle)
- [x] Müzik kartında ilerleme çubuğu + tıklayarak sarma
- [x] Odak modu: Pomodoro odakta bildirimler susar, bitince özet
- [x] Claude Code: tüm oturumlar otomatik (~/.claude/projects kayıtları), VS Code/Cursor penceresi eşleştirme
- [x] GitHub: commit/push efekti (tüm repolar, reflog), çalışılan repoya gelen commit (ls-remote + fetch, ~3 dk; erişilemeyen repo 30 dk bekler)
- [x] Su hatırlatıcısı: kartta zil ve tepsi menüsünden aç/kapa (takip devam eder)
- [ ] Pano geçmişi widget'ı
- [ ] Hızlı ayarlar: ses seviyesi, mikrofon sessize alma, Wi-Fi/Bluetooth kısayolları
- [x] Gerçek .ico uygulama ikonu

## Faz 3: Widget ekosistemi
- [ ] Widget'ları eklenti mimarisine taşıma (IWidget arayüzü, yerleşimi kullanıcı belirler)
- [ ] Takvim (Outlook / Google Calendar), hava durumu, yapılacaklar
- [ ] Profiller (İş / Oyun / Kurgu): farklı uygulama ve widget setleri
- [ ] Geliştirici widget'ları: GitHub, Linear vb.

## Faz 4: Dağıtım
- [x] Sabit klasöre kurulum: `install.ps1` → `%LocalAppData%\Programs\Glint` + Başlat menüsü kısayolu (güncellemek için tekrar çalıştır)
- [x] Kurulum paketi: `build-installer.ps1` → `Glint-Setup-<sürüm>.exe` (Inno Setup; yönetici izni ve .NET gerektirmez,
      kaldırınca başlangıç kaydı ve Claude hook'u temizlenir)
- [ ] Otomatik güncelleme (GitHub Releases'tan)
- [ ] Kod imzalama (SmartScreen uyarısı çıkmasın)
- [ ] Lisans / satış altyapısı

## Geliştirme
```
dotnet build
dotnet run
```
Hatalar `%AppData%\Glint\error.log` dosyasına yazılır.

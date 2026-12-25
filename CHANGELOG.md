# Değişiklik geçmişi

Sürüm numarası `NotifyWatch.csproj` içindeki `<Version>` alanından gelir. Her sürümün dosyaları [Releases](https://github.com/egungor/NotifyWatch/releases) sayfasında `v<sürüm>` etiketiyle durur.

## [1.7.4] — 2026-12-25

### Düzeltildi
- Edge 121 gibi uygulama penceresini kimlikle işaretlemeyen sürümlerde açık pencere bulunamıyordu. Yedek yol: tarayıcı sürecinin başlığı "… - Microsoft Edge" ile bitmeyen pencereleri uygulama penceresi sayılır; başlığında kısayol adı, kural adı ya da site geçen öne getirilir (tek aday varsa o). Bulunamazsa adaylar kayda yazılır.

## [1.7.3] — 2026-12-25

### Düzeltildi
- Masaüstü uygulaması açıkken tıklama yeni pencere açıyordu. Pencere artık yeniden başlatma komutundan (`--app-id`) da tanınıyor; Windows öne getirmeyi engellerse giriş kuyruğu bağlanarak yeniden deneniyor, yine olmazsa pencere görev çubuğunda işaretleniyor — **pencere bulunduysa asla yeni pencere açılmıyor**.
- Pencere bulunamazsa tarayıcı pencereleri ve kimlikleri kayda yazılıyor (tanı için).

## [1.7.2] — 2026-12-25

### Düzeltildi
- Masaüstü uygulaması listesi bazı bilgisayarlarda boş geliyordu. Kısayol argümanları artık dosyanın kendisinden de okunuyor; ayrıca **açık duran uygulama pencereleri** de listeleniyor (kısayol bulunamasa da seçilebilir, kapalıyken `msedge_proxy.exe --app-id` ile başlatılır).
- Liste boşken ayarlarda açıklayıcı bir seçenek görünüyor; taranan klasörler ve bulunanlar kayda yazılıyor.

## [1.7.1] — 2026-12-25

### Eklendi
- **Edge/Chrome'dan masaüstü uygulaması olarak yüklenen siteler** (ör. web posta). Bildirimleri tarayıcı adına geldiği için önceden boş tarayıcı penceresi ya da yeni sekme açılıyordu. Artık kuralın *tıklayınca aç* alanında bu uygulama seçilebiliyor: açıksa penceresi öne gelir, kapalıysa kısayolu başlatılır.
- Ayarlardaki kural satırında ve "farklı adla göster" penceresinde yüklü masaüstü uygulamaları listesi (Başlat menüsü ve masaüstündeki `--app-id` kısayolları).

## [1.7.0] — 2026-12-25

### Eklendi
- **Bildirime tıklayınca ilgili uygulama açılır** (ve bildirim okundu sayılır). Açılacak hedef sırayla:
  1. eşleşen adlandırma kuralındaki *tıklayınca açılacak adres*,
  2. bildirimin kendi bağlantısı (ör. Teams sohbeti; yalnızca güvenli şemalar: http/https, mailto, msteams, outlook, slack…),
  3. tarayıcı bildirimlerinde gönderen site,
  4. uygulamanın kendisi (AUMID ile).
- Ayarlar → Popup → *Bildirime tıklayınca*: "Uygulamayı aç ve okundu say" (varsayılan) / "Yalnızca okundu say".
- Bildirim sağ tık menüsünde "… uygulamasını aç".
- Adlandırma kuralı ve "farklı adla göster" penceresinde *açılacak adres* alanı. Klasik ayarlarda satır biçimi `içerirse = ad | adres`.

## 1.6.0 — 2026-12-17
### Eklendi
- **5 popup tasarımı:** Minimal liste, Kartlar, Uygulama yığınları, Zaman çizelgesi, Simge ızgarası. *Ayarlar → Popup → Tasarım* bölümünden görsel olarak seçilir, anında uygulanır (klasik ayarlar penceresinde açılır liste).
- Popup'ta daha az yazı: alt bilgi satırı ve yardımcı yazılar kaldırıldı; silme sonrası "Geri al" yüzen bir hap olarak görünür.
- CI her tasarımın koyu/açık, fare üzerinde ve silme sonrası görüntülerini Windows'ta alır.
### Düzeltildi
- CI: `latest` release yeniden oluşturulurken GitHub'ın silmeyi geç yansıtmasına karşı yeniden deneme.

## 1.5.1 — 2026-12-17
### Değişti
- Popup'taki 🗑 düğmesi tek tıkla **tümünü siler** (Geri al ile). Okunmuşları / bugünden öncekileri silme seçenekleri sağ tıkta.

## 1.5.0 — 2026-12-17
### Eklendi
- **Tarayıcı bildirimlerinde site tanıma:** Edge/Chrome bildirimlerindeki site satırı (`placement="attribution"`) ayrı okunur, metinden çıkarılır.
- **Adlandırma kuralları:** "içerirse → şu adla göster" (ör. `posta.kurum.gov.tr → Mail`). Popup'ta sağ tık → *farklı adla göster…*, ayarlarda kural düzenleyici ve "tarayıcıdan bildirim gönderen siteler" listesi; avatar rengi; `&` ile birden çok koşul; geçmişe de uygulanır.
- Bildirim ipucunda asıl kaynak (uygulama · site).

## 1.4.0 — 2026-12-17
### Eklendi
- **Kurulum paketi** (Inno Setup): kullanıcı klasörüne, yönetici izni istemeden; Başlat menüsü, "Windows ile başlat", kaldırma kaydı, güncellemede çalışan uygulamayı kapatma.
- Paketin içinde **WebView2 sabit sürümü** (Fixed Version): internetsiz ve WebView2'si eski/bozuk bilgisayarlarda da ayarlar penceresi çalışır. Windows 10 için gereken klasör izinleri kurulumda verilir. CI'da bütün ikili dosyaların Microsoft imzası doğrulanır.
- Uygulama simgesi.
- WebView2 sürümü değişince, daha önce klasik pencereye geçilmiş bilgisayarda modern pencere kendiliğinden yeniden denenir.
- CI: kurulumu sessizce kurup kurulu uygulamada öz testleri çalıştırma ve kaldırma testi.

## 1.3.0 — 2026-12-17
### Düzeltildi
- **Eski WebView2'li Windows 10'da ayarları açınca NotifyWatch kapanıyordu** (`EmbeddedBrowserWebView.dll`, `0x80000003`). Modern ayarlar penceresi artık **ayrı bir süreçte** çalışır; çökerse yalnızca o süreç kapanır, klasik pencere sebebiyle açılır ve o bilgisayarda hatırlanır.
### Eklendi
- Ayar penceresi süreci için öz testler: normal açılış, ayar iletimi, sert çökme, WebView2 başlatılamaması.

## 1.2.1 — 2026-12-17
### Düzeltildi
- Eski WebView2 sürümlerinde bulunmayan ayarlar artık pencereyi kapatmıyor; sayfa 15 saniyede yüklenmezse klasik pencereye geçilir; açılamama sebebi klasik pencerede gösterilir.

## 1.2.0 — 2026-12-17
### Eklendi
- Exe adlarında sürüm numarası; her sürüm için kalıcı `v<sürüm>` release.
- **Sorun giderme kaydı** (`%APPDATA%\NotifyWatch\logs\notifywatch.log`) ve tray menüsünde "Sorun giderme kaydını aç".
- Yakalanmamış hatalar uygulamayı sessizce kapatmaz; kısa uyarı gösterilir.
### Düzeltildi
- WebView2 yokken ayarlar penceresi kapanıyordu: önceden kontrol edilir, klasik pencere açılır ("WebView2'yi indir" bağlantısıyla).
- Klasik ayarlar penceresinde "Kaydet" pencereyi kapatmıyordu; küçük ekranlarda düğmeler görünmüyordu.

## 1.1.0 — 2026-12-14
### Eklendi
- Yeni görünüm: elle çizilen popup (avatarlar, gün grupları, Tümü/Okunmamış), yeni tray ikonu ve sayı rozeti.
- **Modern ayarlar penceresi** (WebView2, stm32-desk-dashboard ayar penceresi tasarımı); tema (Sistem/Açık/Koyu) ve 6 vurgu rengi.
- Görünür "Tümünü okundu say", silme menüsü ve **Geri al**.

## 1.0.0 — 2026-12-14
- İlk sürüm: Windows bildirimlerini izleme (UserNotificationListener + bildirim veritabanı), tray ikonunda sayaç ve yanıp sönme, geçici/sabit popup, uygulama filtresi, geçmiş, Windows ile başlatma.

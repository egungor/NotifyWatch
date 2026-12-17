# NotifyWatch

Windows 10/11 için sistem tepsisi (tray) uygulaması. Herhangi bir uygulamanın Windows bildirimlerini (toast) izler, gözden kaçmasın diye tray ikonunda **okunmamış sayısı rozeti** ve **yanıp sönme** ile haber verir. İsteğe bağlı olarak **her zaman açık ve en üstte duran** bir bildirim popup'ı sabitlenebilir.

<p>
  <img src="docs/images/popup-dark.png" width="300" alt="Popup (koyu tema)">
  <img src="docs/images/popup-light.png" width="300" alt="Popup (açık tema)">
</p>

## Özellikler

- **Tray ikonu**: boştayken içi dolu zil; okunmamış bildirim varken vurgu renginde dolu zil ve kırmızı **sayı rozeti** (1–9, 9+). Yeni bildirimde vurgu renginde bir kareye dönüşerek **yanıp söner**, popup'ı açınca ya da bildirimleri okuyunca durur. Görev çubuğunun açık/koyu temasına uyar. Duraklatılınca üstü çizili görünür.
- **Popup (geçici)**: tray ikonuna tıklayınca açılır, başka yere tıklayınca kapanır. Yeni bildirimde odak çalmadan birkaç saniye görünür (fare üzerindeyse kapanmaz).
- **Popup (sabit)** 📌: her zaman açık ve en üstte kalır, Alt+Tab'da görünmez, başlığından sürüklenir, sağ alt köşeden boyutlandırılır, konumu hatırlanır. Başlığa küçültülünce ince bir şerit olur: okunmamış sayısı ve son bildirim.
- **Liste**: uygulama avatarları, gün grupları (Bugün / Dün / gün adı), *Tümü / Okunmamış* filtresi, okunmamışlarda vurgu çubuğu ve nokta. Tıkla → okundu; üzerine gelince ✕ ile kaldır; sağ tık → kopyala / yoksay.
- **Toplu işlemler**: filtre satırında **✓ Tümünü okundu say** ve 🗑 **tümünü sil** düğmeleri (🗑 sağ tık: yalnızca *okunmuşları* ya da *bugünden öncekileri* sil). Silme sonrası birkaç saniye **Geri al** görünür.
- **Ayarlar penceresi**: stm32-desk-dashboard'daki ayar penceresiyle aynı tasarım (WebView2): solda menü, kartlar, anahtarlar. Değişiklikler anında uygulanır.
- **Tema**: Sistem / Açık / Koyu ve 6 vurgu rengi; popup, menüler, ikon ve ayarlar birlikte değişir.
- **Uygulama filtresi**: görülen uygulamalar listesinden aç/kapa ile seçim ya da ad/AUMID parçası ile elle ekleme.
- **Diğer**: ses, balon bildirimi, uyarıları duraklatma, geçmiş (yeniden başlatmada korunur), Windows ile başlatma, tek örnek çalışma.
- **Odak yardımı / Rahatsız etme** açıkken de çalışır: Windows toast'ı göstermese bile bildirim Bildirim Merkezi'ne düşer ve NotifyWatch onu yakalar.

<p>
  <img src="docs/images/popup-collapsed-dark.png" width="300" alt="Başlığa küçültülmüş sabit popup">
</p>

### Ayarlar

<p>
  <img src="docs/images/settings-general-dark.png" width="420" alt="Ayarlar – Genel (koyu)">
  <img src="docs/images/settings-apps-light.png" width="420" alt="Ayarlar – Uygulamalar (açık)">
</p>

### Tray ikonu

Satırlar 16 / 20 / 24 / 32 piksel; sütunlar: boşta, 3 okunmamış, 9+, yanıp sönme, duraklatıldı, duraklatıldı + okunmamış.

<img src="docs/images/tray-icons-dark.png" width="480" alt="Tray ikonu durumları">

## Bildirimler nasıl okunuyor?

İki kaynak vardır; varsayılan **Otomatik** mod sırayla dener:

1. **UserNotificationListener** (resmi Windows API). Kullanıcının izin vermesi gerekir: *Ayarlar → Gizlilik → Bildirimler → "Uygulamaların bildirimlerime erişmesine izin ver"*. Paketlenmemiş (MSIX olmayan) masaüstü uygulamalarda Windows sürümüne göre erişim reddedilebilir; bu durumda otomatik olarak 2. kaynağa geçilir. Masaüstü uygulamalarda değişiklik olayı desteklenmediği için yoklama (varsayılan 1,5 sn) yapılır.
2. **Bildirim veritabanı** — `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`. Windows'un Bildirim Merkezi'ni tuttuğu SQLite dosyası; izin gerektirmez. Kilitliyse geçici bir kopyası okunur. Belgelenmemiş bir biçim olduğu için gelecekteki Windows sürümlerinde değişebilir.

> Not: Bir uygulama için *"Bildirimleri Bildirim Merkezi'nde göster"* kapalıysa, bildirim hiçbir yere kaydedilmez ve iki kaynak da yakalayamayabilir.

## Derleme

Gereksinim: Windows 10 1809+ ve [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
Ayarlar penceresi **Microsoft Edge WebView2 Runtime** kullanır (Windows 11'de ve güncel Windows 10'da hazır gelir) ve **ayrı bir süreçte** çalışır: WebView2 yoksa, açılamazsa ya da çökerse NotifyWatch etkilenmez, klasik ayarlar penceresi sebebiyle birlikte açılır ve o bilgisayarda bundan sonra klasik pencere kullanılır (penceredeki "tekrar dene" bağlantısıyla geri alınır).

Sorun giderme kaydı: `%APPDATA%\NotifyWatch\logs\notifywatch.log` (tray menüsü → "Sorun giderme kaydını aç").

## Kurulum

[Releases](https://github.com/egungor/NotifyWatch/releases) sayfasında her sürüm için üç dosya var:

| Dosya | Ne zaman |
|---|---|
| `NotifyWatch-<sürüm>-setup-win-x64.exe` | **Önerilen.** Kullanıcı klasörüne kurar (`%LOCALAPPDATA%\Programs\NotifyWatch`), yönetici izni istemez, internet gerektirmez. Microsoft Edge WebView2'nin sabit sürümü içinde gelir: bilgisayardaki WebView2 eski/bozuksa ya da kurum politikası güncellemeyi engelliyorsa da ayarlar penceresi çalışır. Başlat menüsü kısayolu, "Windows ile başlat", Uygulamalar listesinden kaldırma. |
| `NotifyWatch-<sürüm>-win-x64.exe` | Kurulumsuz tek dosya. Ayarlar penceresi için bilgisayardaki WebView2'yi kullanır. |
| `NotifyWatch-<sürüm>-win-x64-net8-runtime.exe` | Küçük tek dosya; .NET 8 Desktop Runtime kurulu olmalı. |

Sessiz kurulum (ör. toplu dağıtım): `NotifyWatch-<sürüm>-setup-win-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /TASKS=startup`

Paketteki WebView2, derleme sırasında Microsoft'un Fixed Version `.cab` dosyalarını aynen yayımlayan [ciderapp/WebView2-Archives](https://github.com/ciderapp/WebView2-Archives) arşivinden alınır ve CI'da **tüm .exe/.dll dosyalarının Microsoft imzası doğrulanır**. Sabit sürüm kendiliğinden güncellenmez; her yeni NotifyWatch derlemesi en güncel sabit sürümü alır. Windows 10'da gereken klasör izinlerini (`ALL APPLICATION PACKAGES`) kurulum verir.

CI her derlemede kurulumu sessizce kurar, kurulu uygulamada öz testleri paket içi WebView2 ile çalıştırır ve kaldırır.

Hazır exe: [Releases → latest](https://github.com/egungor/NotifyWatch/releases/tag/latest) (her `main` push'unda GitHub Actions derler).
Dosya adları sürümü içerir: `NotifyWatch-<sürüm>-win-x64.exe` (kurulumsuz) ve `NotifyWatch-<sürüm>-win-x64-net8-runtime.exe`.
Sürüm numarası `NotifyWatch.csproj` içindeki `<Version>` alanından gelir; her sürüm ayrıca `v<sürüm>` adlı kalıcı bir release olarak saklanır.

Ekran görüntülerini üretmek için: `NotifyWatch.exe --screenshots <klasör>` (örnek verilerle; gerçek ayarlara dokunmaz).

```powershell
cd NotifyWatch
dotnet build -c Release
dotnet run
```

Tek dosya olarak yayınlama:

```powershell
# .NET 8 Desktop Runtime kurulu makineler için (küçük boyut)
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

# Runtime gerektirmeyen sürüm
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Çıktı: `bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\NotifyWatch.exe`

## Dosyalar

| Yol | İçerik |
|---|---|
| `%APPDATA%\NotifyWatch\settings.json` | Ayarlar |
| `%APPDATA%\NotifyWatch\history.json` | Bildirim geçmişi |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NotifyWatch` | "Windows ile başlat" |

## Kod yapısı

```
Program.cs                         Tek örnek kontrolü, başlatma
TrayAppContext.cs                  Tray ikonu, menü, yoklama döngüsü, uyarı mantığı
Models/NotificationItem.cs         Bildirim modeli
Models/AppSettings.cs              Ayarlar + filtre
Services/NotificationStore.cs      Geçmiş, okunmamış sayısı, tekrar engelleme
Services/StartupManager.cs         Windows ile başlat
Sources/ListenerNotificationSource UserNotificationListener kaynağı
Sources/DatabaseNotificationSource wpndatabase.db kaynağı
Sources/AppNameHelper.cs           AUMID → okunabilir uygulama adı
UI/Theme.cs                        Renk sistemi (koyu/açık, vurgu renkleri)
UI/Glyphs.cs                       Vektör zil, yuvarlak dikdörtgen, hap şekilleri
UI/TrayIconRenderer.cs             Dinamik ikon (rozet, yanıp sönme, duraklatıldı)
UI/PopupForm.cs                    Elle çizilen geçici / sabit popup
UI/ModernMenuRenderer.cs           Tema uyumlu menüler
UI/SettingsWindow.cs + settings.html  WebView2 ayarlar penceresi
UI/SettingsForm.cs                 Yedek (klasik) ayarlar penceresi
Services/ScreenshotMode.cs         --screenshots modu (CI tasarım doğrulaması)
```

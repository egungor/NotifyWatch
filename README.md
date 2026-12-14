# NotifyWatch

Windows 10/11 için sistem tepsisi (tray) uygulaması. Herhangi bir uygulamanın Windows bildirimlerini (toast) izler, gözden kaçmasın diye tray ikonunda **okunmamış sayısı rozeti** ve **yanıp sönme** ile haber verir. İsteğe bağlı olarak **her zaman açık ve en üstte duran** bir bildirim popup'ı sabitlenebilir.

## Özellikler

- **Tray ikonu**: zil simgesi + kırmızı okunmamış rozeti (1–9, 9+); yeni bildirimde turuncu yanıp söner. Popup'ı açınca ya da bildirimleri okuyunca durur.
- **Popup (geçici mod)**: tray ikonuna sol tık → açılır, başka yere tıklayınca kapanır. Yeni bildirim geldiğinde odak çalmadan birkaç saniye görünür (fare üzerindeyse kapanmaz).
- **Popup (sabitlenmiş mod)** 📌: her zaman açık ve en üstte kalır (başka pencereler öne geçse bile periyodik olarak en üste döner), Alt+Tab / görev çubuğunda görünmez, başlığından sürüklenir, sağ alt köşeden boyutlandırılır, konumu hatırlanır. **Başlığa küçült** düğmesiyle (veya başlığa çift tıklayarak) ince bir şerit hâline gelir; şeritte son okunmamış bildirim ve sayısı yazar, yeni bildirimde başlık turuncu yanıp söner.
- **Liste**: uygulama adı, zaman, başlık, gövde; okunmamışlar turuncu çizgiyle işaretli. Tıkla → okundu. Sağ tık → okundu işaretle / metni kopyala / sil / *bu uygulamayı yoksay*. Üzerine gelince tam metin ipucu olarak görünür.
- **Filtre**: tüm uygulamalar, yalnızca listedekiler veya listedekiler hariç (ad ya da AUMID parçası ile eşleşir).
- **Diğer**: ses, balon bildirimi, uyarıları duraklatma, geçmiş (yeniden başlatmada korunur), Windows ile başlatma, tek örnek çalışma.
- **Odak yardımı / Rahatsız etme** açıkken de çalışır: Windows toast'ı göstermese bile bildirim Bildirim Merkezi'ne düşer ve NotifyWatch onu yakalar.

## Bildirimler nasıl okunuyor?

İki kaynak vardır; varsayılan **Otomatik** mod sırayla dener:

1. **UserNotificationListener** (resmi Windows API). Kullanıcının izin vermesi gerekir: *Ayarlar → Gizlilik → Bildirimler → "Uygulamaların bildirimlerime erişmesine izin ver"*. Paketlenmemiş (MSIX olmayan) masaüstü uygulamalarda Windows sürümüne göre erişim reddedilebilir; bu durumda otomatik olarak 2. kaynağa geçilir. Masaüstü uygulamalarda değişiklik olayı desteklenmediği için yoklama (varsayılan 1,5 sn) yapılır.
2. **Bildirim veritabanı** — `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`. Windows'un Bildirim Merkezi'ni tuttuğu SQLite dosyası; izin gerektirmez. Kilitliyse geçici bir kopyası okunur. Belgelenmemiş bir biçim olduğu için gelecekteki Windows sürümlerinde değişebilir.

> Not: Bir uygulama için *"Bildirimleri Bildirim Merkezi'nde göster"* kapalıysa, bildirim hiçbir yere kaydedilmez ve iki kaynak da yakalayamayabilir.

## Derleme

Gereksinim: Windows 10 1809+ ve [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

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
UI/TrayIconRenderer.cs             Dinamik ikon (rozet, yanıp sönme, duraklatıldı)
UI/PopupForm.cs                    Geçici / sabitlenmiş popup
UI/SettingsForm.cs                 Ayarlar penceresi
```

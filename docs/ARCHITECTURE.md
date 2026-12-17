# NotifyWatch mimarisi

Bu belge NotifyWatch'ın nasıl çalıştığını, bileşenlerini ve derleme/sürüm sürecini anlatır. Kullanım için [README](../README.md)'ye bakın.

## Genel bakış

```
┌──────────────────────────── NotifyWatch.exe (ana süreç, tray) ────────────────────────────┐
│                                                                                          │
│  Bildirim kaynağı ──yoklama──▶ AppRuleEngine ──▶ filtre ──▶ NotificationStore ──▶ PopupForm│
│  (Listener | Veritabanı)        (site, kural)    (IsAllowed)  (geçmiş, okunmamış)   (5 tasarım)│
│                                                                     │                    │
│                                                                     └──▶ TrayIconRenderer │
│                                                                                          │
│  TrayAppContext ◀──── isimli boru (JSON satırları) ────▶ NotifyWatch.exe --settings-ui    │
│  (ISettingsHost)                                         (alt süreç: WebView2 + settings.html)│
└──────────────────────────────────────────────────────────────────────────────────────────┘
```

Uygulama tek bir WinForms süreci olarak tray'de çalışır (`TrayAppContext`). Modern ayarlar penceresi ayrı bir alt süreçtir (aşağıda).

## Bildirimlerin okunması

| Kaynak | Sınıf | Notlar |
|---|---|---|
| Windows API | `ListenerNotificationSource` | `UserNotificationListener`; kullanıcı izni gerekir. Masaüstü uygulamalarında değişiklik olayı olmadığı için `GetNotificationsAsync` ile yoklanır. Paketsiz uygulamada erişim reddedilebilir. |
| Bildirim veritabanı | `DatabaseNotificationSource` | `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db` (SQLite). Salt okunur açılır; kilitliyse geçici kopyası okunur. Toast XML'i ayrıştırılır; `placement="attribution"` satırı **site** olarak ayrılır. |

*Otomatik* modda önce Windows API denenir; başlatılamazsa ya da art arda 5 yoklama başarısız olursa veritabanına geçilir. İlk yoklamada Bildirim Merkezi'nde bekleyenler "okunmuş" olarak geçmişe alınır, uyarı verilmez.

## Bir bildirimin yolu

1. Kaynak yeni bildirimleri döndürür (`NotificationItem`).
2. Kendi balon bildirimlerimiz ayıklanır (döngüye girmesin).
3. `AppRuleEngine.Apply`: tarayıcı bildirimlerinde site satırı metinden ayrılır (`Site`), asıl uygulama `OriginalAppName/Id` olarak saklanır, ilk eşleşen **adlandırma kuralı** `AppName`/`AppId`/`ColorIndex`'i değiştirir (`kural:<Ad>`).
4. `AppSettings.IsAllowed`: uygulama filtresi (kural adı da filtrelenebilir).
5. `NotificationStore.AddRange`: anahtar ve içerik imzasıyla tekrar engellenir.
6. Uyarı: tray ikonu yanıp söner, ses/balon (ayara göre), popup kısa süre açılır ya da sabitse başlığı yanıp söner.

Kurallar değişince `ReapplyRules` bütün geçmişe yeniden uygular (asıl ad saklandığı için kural silinince geri dönülür).

## Popup (`UI/PopupForm.cs`)

Tamamı elle çizilen, alt kontrolü olmayan bir pencere. Ortak altyapı: geçici/sabit mod, en üstte tutma, sürükleme, boyutlandırma, başlığa küçültme, menüler, silme + geri al, tema.

Tasarıma özgü kısım iki adımdır:

- `Rebuild()` — seçili `PopupStyle`'a göre içeriği **bloklara** böler (`Day`, `Item`, `Group`, `WellItem`; ızgarada ayrıca `Tile`). Her blok içerik koordinatında `Y`/`H` taşır; kaydırma `_scroll` ile yapılır.
- `Paint<Tasarım>()` — blokları çizer. `HitTest()` aynı bloklardan tıklanan öğeyi bulur.

| Tasarım | Bloklar | Not |
|---|---|---|
| Minimal | Day + Item (46 px) | "Bugün" ayracı gösterilmez |
| Kartlar | Item (64 px) | Tümü/Yeni seçici başlıkta; eylemler alttaki yüzen çubukta |
| Yığınlar | Group | Uygulamaya göre; kapalı yığında son bildirim + katmanlar, açıkta en fazla 8 |
| Zaman çizelgesi | Day + Item (56 px) | Saat sütunu, çizgi, halkalı avatar |
| Izgara | Tile + WellItem | Seçili uygulamanın bildirimleri alttaki kutuda |

## Ayarlar penceresi

- `settings.html` (gömülü kaynak) WebView2 içinde gösterilir; programla `chrome.webview.postMessage` ve `message` olaylarıyla konuşur. Ağ erişimi ve dış dosya yoktur (CSP `default-src 'none'`).
- **Ayrı süreç:** WebView2 eski/bozuk bir çalışma zamanında yerel kodda çökebilir (ör. `0x80000003`). Bu yüzden pencere `NotifyWatch.exe --settings-ui <boru>` alt sürecinde açılır (`SettingsChild`). Ana süreç (`SettingsProcess`) isimli boru üzerinden satır başına bir JSON mesajı alışverişi yapar:
  - ana → alt: `state`, `activate`, `close`
  - alt → ana: `ready`, `failed`, `closed`, `set`, `startup`, `pause`, `filterApps`, `appRules`, `action`, `page`
- Alt süreç çökerse ya da başlatılamazsa ana süreç **klasik ayarlar penceresini** (`SettingsForm`) sebebiyle açar ve `ClassicSettings` ayarıyla hatırlar; kullanılan WebView2 sürümü değişince modern pencere yeniden denenir.
- WebView2 çalışma zamanı seçimi: `NotifyWatch.exe`'nin yanında `WebView2\msedgewebview2.exe` varsa (kurulum paketi) o **sabit sürüm**, yoksa sistemdeki Evergreen sürüm kullanılır.

## Kayıt ve hata yakalama

- `Services/Log.cs` → `%APPDATA%\NotifyWatch\logs\notifywatch.log` (alt süreç satırları `[ayarlar süreci]` önekiyle).
- `Program.InstallCrashHandlers`: arayüz iş parçacığındaki yakalanmamış hatalar kaydedilir, uygulama çalışmaya devam eder; ölümcül hatalar da kaydedilir. Yerel koddaki çökmeler yakalanamaz; bunlar için Windows Olay Görüntüleyicisi'ne bakılır.

## Derleme, test ve sürüm (GitHub Actions)

`.github/workflows/build.yml`, `main`'e her push'ta Windows üzerinde:

1. Sürümü `NotifyWatch.csproj` `<Version>`'dan okur.
2. Üç biçimde yayınlar: kurulumsuz tek dosya, .NET gerektiren küçük tek dosya, kurulum için klasör.
3. **WebView2 Fixed Version**'ı indirir ([ciderapp/WebView2-Archives](https://github.com/ciderapp/WebView2-Archives), önbellekli), açar; `msedgewebview2.exe` ve **bütün .exe/.dll dosyalarının Microsoft Authenticode imzasını** ve sürümünü doğrular.
4. `--screenshots` ile tasarım görüntülerini alır ve öz testleri çalıştırır: adlandırma kuralları, ayar alt süreci (normal, ayar iletimi, sert çökme, WebView2 yok), klasik pencereye düşme. "BAŞARISIZ" ya da tamamlanmama derlemeyi durdurur.
5. Inno Setup ile kurulum paketini derler (`installer/NotifyWatch.iss`).
6. Kurulumu **sessizce kurar**, klasör izinlerini ve başlangıç kaydını kontrol eder, **kurulu uygulamada** öz testleri paket içi WebView2 ile çalıştırır, sonra **kaldırır** ve temizlendiğini doğrular.
7. Dosyaları `v<sürüm>` (kalıcı) ve `latest` (önizleme görselleriyle) release'lerine yükler.

### Kurulum paketi (`installer/NotifyWatch.iss`)

- `PrivilegesRequired=lowest`, hedef `{autopf}\NotifyWatch` → `%LOCALAPPDATA%\Programs\NotifyWatch`.
- `{app}\WebView2` altına sabit sürüm; Windows 10'da App Container içinde çalışan görüntü süreci için `icacls` ile `*S-1-15-2-1` ve `*S-1-15-2-2` okuma izinleri (Microsoft belgesi, Fixed Version 120+).
- Güncellemede çalışan NotifyWatch kapatılır; kaldırmada başlangıç kaydı ve WebView2 önbelleği silinir, ayarlar ve geçmiş (`%APPDATA%\NotifyWatch`) korunur.

## Bilinen sınırlar

- "Bildirim Merkezi'nde göster" kapalı uygulamaların bildirimleri hiçbir kaynakta görünmez.
- Bildirim veritabanı biçimi belgelenmemiştir; Windows güncellemeleriyle değişebilir.
- Paketteki WebView2 kendiliğinden güncellenmez; güvenlik güncellemeleri için yeni NotifyWatch sürümü kurulmalıdır.
- Exe ve kurulum imzasızdır (SmartScreen uyarısı).

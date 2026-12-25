# NotifyWatch

Windows 10/11 için sistem tepsisi (tray) uygulaması. Bilgisayardaki **bütün uygulamaların Windows bildirimlerini** izler; gözden kaçmasın diye tray ikonunda **okunmamış sayısı rozeti** ve **yanıp sönme** ile haber verir. İstenirse bildirimler **her zaman açık ve en üstte duran** bir popup'ta tutulur.

<table>
  <tr>
    <td align="center"><img src="docs/images/style-minimal-dark.png" width="180" alt="Minimal liste"><br><sub><b>Minimal liste</b></sub></td>
    <td align="center"><img src="docs/images/style-cards-dark.png" width="180" alt="Kartlar"><br><sub><b>Kartlar</b></sub></td>
    <td align="center"><img src="docs/images/style-stacks-dark.png" width="180" alt="Uygulama yığınları"><br><sub><b>Uygulama yığınları</b></sub></td>
    <td align="center"><img src="docs/images/style-timeline-dark.png" width="180" alt="Zaman çizelgesi"><br><sub><b>Zaman çizelgesi</b></sub></td>
    <td align="center"><img src="docs/images/style-grid-dark.png" width="180" alt="Simge ızgarası"><br><sub><b>Simge ızgarası</b></sub></td>
  </tr>
</table>

<sub>Görseller CI'da Windows üzerinde örnek verilerle, pencere ekrandayken alınır (`--screenshots`).</sub>

## İndir ve kur

[Releases](https://github.com/egungor/NotifyWatch/releases) sayfasında her sürüm için üç dosya bulunur:

| Dosya | Ne zaman |
|---|---|
| `NotifyWatch-<sürüm>-setup-win-x64.exe` | **Önerilen.** Kullanıcı klasörüne kurar (`%LOCALAPPDATA%\Programs\NotifyWatch`), **yönetici izni istemez, internet gerektirmez**. Ayarlar penceresinin kullandığı Microsoft Edge WebView2 içinde gelir; bilgisayardaki WebView2 eski/bozuksa ya da kurum politikası güncellemeyi engelliyorsa da çalışır. Başlat menüsü kısayolu, "Windows ile başlat", Uygulamalar listesinden kaldırma. |
| `NotifyWatch-<sürüm>-win-x64.exe` | Kurulumsuz tek dosya. Ayarlar penceresi için bilgisayardaki WebView2'yi kullanır. |
| `NotifyWatch-<sürüm>-win-x64-net8-runtime.exe` | Küçük tek dosya; .NET 8 Desktop Runtime kurulu olmalı. |

- **Son derleme:** [Releases → latest](https://github.com/egungor/NotifyWatch/releases/tag/latest) (her `main` push'unda yenilenir).
- **Sessiz kurulum** (toplu dağıtım): `NotifyWatch-<sürüm>-setup-win-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /TASKS=startup`
- Exe'ler imzasız olduğu için ilk açılışta SmartScreen uyarısı çıkabilir: *Ek bilgi → Yine de çalıştır*.
- Gereksinim: Windows 10 1809 (17763) veya üzeri, x64.

## Özellikler

### Popup — 5 tasarım
*Ayarlar → Popup → Tasarım* bölümünden seçilir, anında uygulanır (varsayılan: **Minimal liste**).

| Tasarım | Özellik |
|---|---|
| **Minimal liste** | Her bildirim tek satır: nokta, avatar, kalın başlık + soluk metin, zaman. "Dün" gibi ayraçlar yalnızca gerektiğinde. En sade ve en sık göz atılan. |
| **Kartlar** | Her bildirim ayrı kart; okunmamışlar avatar köşesindeki noktayla belli. Üstte büyük okunmamış sayısı ve **Tümü / Yeni** seçici, altta yüzen **Tümünü oku · 🗑 · ⚙** çubuğu. |
| **Uygulama yığınları** | Bildirimler uygulamaya göre yığılır; yığında yalnızca son bildirim görünür, gerisi arkada katman olarak durur. Yığına tıklayınca açılır ve o uygulamanın bildirimleri okunur. |
| **Zaman çizelgesi** | Dikey çizgi üzerinde: solda saat, çizgi üzerinde uygulama avatarı (okunmamışlarda vurgu halkası), sağda başlık ve metin. |
| **Simge ızgarası** | Üstte yalnızca uygulama simgeleri ve kırmızı sayı rozetleri; seçilen uygulamanın bildirimleri altta listelenir. En az yazı. |

Bütün tasarımlarda:

- **Tıkla** → okundu. **Üzerine gel** → ✕ ile listeden kaldır. **Sağ tık** → okundu işaretle, metni kopyala, kaldır, *farklı adla göster*, *bu uygulamayı yoksay*.
- **✓ Tümünü okundu say** ve **🗑 Tümünü sil** tek tıkla çalışır. Silme sonrası birkaç saniye **"N bildirim silindi · Geri al"** görünür. 🗑'ye **sağ tıklayınca** yalnızca *okunmuşları* ya da *bugünden öncekileri* silme seçenekleri çıkar.
- **Geçici mod:** tray ikonuna tıklayınca açılır, başka yere tıklayınca kapanır; yeni bildirimde odak çalmadan birkaç saniye görünür (fare üzerindeyse kapanmaz).
- **Sabit mod** 📌: her zaman açık ve en üstte, Alt+Tab'da görünmez, başlığından sürüklenir, sağ alt köşeden boyutlandırılır, konumu hatırlanır. **Başlığa küçült** (˄ ya da başlığa çift tıklama) ile ince bir şerit olur: okunmamış sayısı ve son bildirim.

<img src="docs/images/popup-collapsed-dark.png" width="400" alt="Başlığa küçültülmüş sabit popup">

### Tray ikonu
Boştayken içi dolu zil; okunmamış varken vurgu renginde zil ve kırmızı **sayı rozeti** (1–9, 9+). Yeni bildirimde vurgu renginde bir kareye dönüşüp **yanıp söner**; popup açılınca ya da bildirimler okununca durur. Görev çubuğunun açık/koyu temasına uyar; uyarılar duraklatılınca üstü çizili görünür.

<img src="docs/images/tray-icons-dark.png" width="420" alt="Tray ikonu durumları"><br>
<sub>Satırlar 16 / 20 / 24 / 32 piksel; sütunlar: boşta, 3 okunmamış, 9+, yanıp sönme, duraklatıldı, duraklatıldı + okunmamış.</sub>

### Tarayıcı bildirimleri ve adlandırma kuralları
Tarayıcıda açık web uygulamalarının (ör. kurum içi web posta istemcisi) bildirimleri Windows'a **"Microsoft Edge"** ya da **"Chrome"** olarak gelir; hangi siteden geldiği ayrı bir satırda yazar. NotifyWatch bu site satırını tanır ve metinden ayırır. **Adlandırma kuralı** ile bu bildirimler kendi adıyla, ayrı bir uygulama gibi gösterilir:

```
posta.kurum.gov.tr  →  Mail
```

- Popup'ta bildirime sağ tık → **"… bildirimlerini farklı adla göster…"** (eşleşme ve ad önerisi hazır gelir; avatar rengi seçilebilir; *"Yalnızca bu uygulamanın bildirimlerini izle"* seçeneği ile sadece Mail izlenir).
- *Ayarlar → Uygulamalar → Adlandırma kuralları*: kural ekle/sil; **"Tarayıcıdan bildirim gönderen siteler"** listesinden tek tıkla ad verme.
- Eşleşme metni uygulama adında, kimliğinde (AUMID), sitede, başlıkta ya da metinde aranır; birden çok koşul için `&` (ör. `edge & posta`).
- Kural geçmişteki bildirimlere de uygulanır; silinince bildirimler asıl adına döner. Asıl kaynak, bildirimin ipucunda (*Kaynak: Microsoft Edge · site*) görünür.

### Ayarlar
stm32-desk-dashboard ayar penceresiyle aynı tasarımda (WebView2): solda menü, kartlar, anahtarlar. Değişiklikler anında uygulanır.

<p>
  <img src="docs/images/settings-popup-dark.png" width="420" alt="Ayarlar – Popup tasarımı seçimi">
  <img src="docs/images/settings-apps-dark.png" width="420" alt="Ayarlar – Uygulamalar ve adlandırma kuralları">
</p>

| Sayfa | İçerik |
|---|---|
| Genel | Windows ile başlat, uyarıları duraklat, bildirim kaynağı ve kontrol sıklığı |
| Uyarılar | Yanıp sönme, popup'ı kısa süre açma ve süresi, ses, balon bildirimi, örnek bildirim |
| Popup | **Tasarım (5 seçenek)**, sabitle, başlığa küçült, saydamlık, konumu sıfırla |
| Görünüm | Tema (Sistem / Açık / Koyu), 6 vurgu rengi |
| Uygulamalar | Filtre (tümü / yalnızca seçilenler / seçilenler hariç), görülen uygulamalar, adlandırma kuralları, tarayıcı siteleri |
| Hakkında | Sürüm, istatistik, veri klasörü, geçmişi temizle |

Modern ayarlar penceresi **ayrı bir süreçte** çalışır. WebView2 yoksa, açılamazsa ya da çökerse NotifyWatch etkilenmez: **klasik ayarlar penceresi** sebebiyle birlikte açılır ve o bilgisayarda bundan sonra klasik pencere kullanılır (penceredeki *"Yeni görünümlü pencereyi tekrar dene"* bağlantısıyla geri alınır; WebView2 sürümü değişince kendiliğinden yeniden denenir).

### Diğer
- **Tema:** Sistem / Açık / Koyu ve 6 vurgu rengi; popup, menüler, tray ikonu ve ayarlar birlikte değişir.
- **Uygulama filtresi:** görülen uygulamalar listesinden aç/kapa ya da ad/AUMID parçası ile elle ekleme.
- Ses, balon bildirimi, uyarıları duraklatma, geçmiş (yeniden başlatmada korunur), Windows ile başlatma, tek örnek çalışma.
- **Odak yardımı / Rahatsız etme** açıkken de çalışır: Windows toast'ı göstermese bile bildirim Bildirim Merkezi'ne düşer ve NotifyWatch onu yakalar.

## Bildirimler nasıl okunuyor?

İki kaynak vardır; varsayılan **Otomatik** mod sırayla dener:

1. **UserNotificationListener** (resmi Windows API). Kullanıcının izin vermesi gerekir: *Ayarlar → Gizlilik → Bildirimler → "Uygulamaların bildirimlerime erişmesine izin ver"*. Paketlenmemiş (MSIX olmayan) masaüstü uygulamalarında Windows sürümüne göre erişim reddedilebilir; bu durumda otomatik olarak 2. kaynağa geçilir. Masaüstü uygulamalarında değişiklik olayı desteklenmediği için yoklama (varsayılan 1,5 sn) yapılır.
2. **Bildirim veritabanı** — `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`. Windows'un Bildirim Merkezi'ni tuttuğu SQLite dosyası; izin gerektirmez. Kilitliyse geçici bir kopyası okunur. Belgelenmemiş bir biçim olduğu için gelecekteki Windows sürümlerinde değişebilir.

> Bir uygulama için *"Bildirimleri Bildirim Merkezi'nde göster"* kapalıysa bildirim hiçbir yere kaydedilmez ve iki kaynak da yakalayamayabilir.

## Sorun giderme

| Belirti | Ne yapmalı |
|---|---|
| Ayarlar penceresi açılmıyor / boş açılıp kapanıyor | Kurulumlu sürümü kullanın (WebView2 içinde gelir). Klasik pencere açılıyorsa üstteki turuncu şeritte sebep yazar. |
| Bir uygulamanın bildirimleri gelmiyor | O uygulama için Windows'ta *"Bildirim Merkezi'nde göster"* açık olmalı. *Ayarlar → Genel → Kaynak*'ta diğer kaynağı deneyin. |
| Tarayıcıdaki web uygulaması "Microsoft Edge" olarak görünüyor | Bildirime sağ tık → *farklı adla göster…* (bkz. adlandırma kuralları). |
| Hata ayrıntısı | Tray menüsü → **Sorun giderme kaydını aç** → `%APPDATA%\NotifyWatch\logs\notifywatch.log`. İlk satırlarda sürüm, Windows ve WebView2 bilgisi bulunur. Uygulama tamamen kapanıyorsa *Olay Görüntüleyicisi → Windows Günlükleri → Uygulama* kaydına bakın. |

## Dosyalar

| Yol | İçerik |
|---|---|
| `%APPDATA%\NotifyWatch\settings.json` | Ayarlar (tasarım, tema, filtre, adlandırma kuralları…) |
| `%APPDATA%\NotifyWatch\history.json` | Bildirim geçmişi |
| `%APPDATA%\NotifyWatch\logs\notifywatch.log` | Sorun giderme kaydı (1 MB'ı geçince `.old`'a döner) |
| `%LOCALAPPDATA%\NotifyWatch\WebView2` | Ayarlar penceresinin tarayıcı önbelleği |
| `%LOCALAPPDATA%\Programs\NotifyWatch` | Kurulum klasörü (kurulumlu sürüm) |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NotifyWatch` | "Windows ile başlat" |

## Geliştirme

Gereksinim: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), Windows 10 1809+.

```powershell
dotnet build -c Release
dotnet run
```

Yayınlama:

```powershell
# Kurulum paketi için klasör (CI bunu Inno Setup ile paketler)
dotnet publish -c Release -r win-x64 --self-contained true -o out/app

# Kurulumsuz tek dosya
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Komut satırı modları (geliştirme ve CI içindir):

| Argüman | Ne yapar |
|---|---|
| `--screenshots <klasör>` | Örnek verilerle bütün tasarımların, tray ikonlarının ve ayar sayfalarının görüntülerini alır, öz testleri çalıştırır ve çıkar. Gerçek ayarlara/geçmişe dokunmaz. |
| `--settings-ui <boru>` | Modern ayarlar penceresinin alt süreci (ana uygulama başlatır). |

**Sürüm çıkarmak:** `NotifyWatch.csproj` içindeki `<Version>` numarasını artırıp `main`'e push edin. GitHub Actions derler, öz testleri çalıştırır, kurulum paketini sessizce kurup kurulu uygulamayı test eder ve dosyaları `v<sürüm>` ve `latest` release'lerine yükler. Ayrıntılar: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Değişiklikler: [CHANGELOG.md](CHANGELOG.md).

## Kod yapısı

```
Program.cs                          Giriş: tek örnek, hata yakalayıcılar, --screenshots / --settings-ui modları
TrayAppContext.cs                   Tray ikonu ve menüsü, yoklama döngüsü, uyarı mantığı, ayarların uygulanması
Models/NotificationItem.cs          Bildirim (asıl uygulama, site, kural rengi dahil)
Models/AppSettings.cs               Ayarlar, filtre, adlandırma kuralları, popup tasarımı
Sources/ListenerNotificationSource  UserNotificationListener kaynağı
Sources/DatabaseNotificationSource  wpndatabase.db kaynağı (toast XML, site satırı)
Sources/AppNameHelper.cs            AUMID → okunabilir uygulama adı
Services/NotificationStore.cs       Geçmiş, okunmamış sayısı, tekrar engelleme, geri al
Services/AppRuleEngine.cs           Tarayıcı site tanıma ve adlandırma kuralları
Services/SettingsIpc.cs             Ayarlar penceresi alt süreci ve isimli boru iletişimi
Services/StartupManager.cs          Windows ile başlat
Services/Log.cs                     Sorun giderme kaydı
Services/ScreenshotMode.cs          --screenshots: görüntüler ve öz testler (CI)
UI/PopupForm.cs                     Elle çizilen popup, 5 tasarım
UI/TrayIconRenderer.cs              Dinamik tray ikonu
UI/Theme.cs, UI/Glyphs.cs           Renk sistemi; zil, yuvarlak dikdörtgen, hap şekilleri
UI/ModernMenuRenderer.cs            Tema uyumlu menüler
UI/SettingsWindow.cs + settings.html Modern ayarlar penceresi (WebView2)
UI/SettingsForm.cs                  Klasik (yedek) ayarlar penceresi
UI/RenameDialog.cs                  "Farklı adla göster" penceresi
installer/NotifyWatch.iss           Inno Setup kurulum betiği
.github/workflows/build.yml         Derleme, test, kurulum testi, release
```

## Bildirime tıklayınca uygulamayı açma

Popup'ta bir bildirime tıklayınca ilgili uygulama ya da sayfa açılır ve bildirim okundu sayılır (Ayarlar → Popup → *Bildirime tıklayınca* ile "Yalnızca okundu say"a çevrilebilir). Açılacak hedef şu sırayla seçilir:

| Sıra | Hedef | Örnek |
|---|---|---|
| 1 | Eşleşen adlandırma kuralındaki **tıklayınca açılacak adres** | `posta.kurum.gov.tr → Mail`, adres `http://posta.kurum.gov.tr` |
| 2 | Bildirimin kendi bağlantısı (yalnızca güvenli şemalar) | Teams sohbeti, Outlook e-postası |
| 3 | Tarayıcı bildirimlerinde gönderen site | `https://posta.kurum.gov.tr` |
| 4 | Uygulamanın kendisi (AUMID ile; açıksa genelde öne gelir) | Outlook, WhatsApp |

**Edge'den masaüstü uygulaması olarak yüklenen siteler:** Bu uygulamaların bildirimleri "Microsoft Edge" adına gelir; adres verilirse normal Edge'de yeni sekme açılır. Bunun yerine kuralın *tıklayınca aç* alanında listeden **Masaüstü uygulaması** seçin (ya da `.lnk` kısayolunun yolunu yazın). NotifyWatch o uygulamanın penceresini, Windows'un pencereye verdiği uygulama kimliğinden (AppUserModelID) tanır: açıksa öne getirir, kapalıysa kısayolu başlatır.

`file:`, `ms-msdt:` gibi kötüye kullanılabilecek bağlantı türleri bildirimlerden gelse de açılmaz. Klasik ayarlarda kural satırı: `içerirse = ad | adres`.

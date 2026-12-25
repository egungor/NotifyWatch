using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using NotifyWatch.Models;
using NotifyWatch.UI;
using WinTimer = System.Windows.Forms.Timer;

namespace NotifyWatch.Services;

/// <summary>
/// "NotifyWatch.exe --screenshots &lt;klasör&gt;" : örnek verilerle popup, tray ikonları ve ayarlar sayfalarının
/// PNG görüntülerini üretip çıkar. CI'da tasarımı doğrulamak ve README görselleri için kullanılır.
/// Gerçek ayarlara/geçmişe dokunmaz.
/// </summary>
internal sealed class ScreenshotMode : ApplicationContext
{
    private readonly string _dir;
    private static readonly List<AppRule> DemoRules = new() { new AppRule { Match = "posta.kurum.gov.tr", Name = "Mail", Color = 1 } };
    private readonly AppSettings _settings = new()
    {
        PopupPinned = true, Filter = FilterMode.ExceptListed, FilterApps = new() { "Outlook" }, AppRules = DemoRules
    };
    private readonly NotificationStore _store = new(300);
    private readonly WinTimer _start = new() { Interval = 100 };
    private readonly WinTimer _watchdog = new() { Interval = 150_000 };
    private static string? _lastAppliedSetting;

    public static void Run(string dir)
    {
        Application.Run(new ScreenshotMode(dir));
    }

    private ScreenshotMode(string dir)
    {
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
        Theme.Initialize(_settings);
        FillDemo(_store);

        _watchdog.Tick += (_, _) => { Log("zaman aşımı"); ExitThread(); };
        _watchdog.Start();
        _start.Tick += async (_, _) =>
        {
            _start.Stop();
            try { await RunAll(); }
            catch (Exception ex) { Log("HATA: " + ex); }
            ExitThread();
        };
        _start.Start();
    }

    private void Log(string s) => File.AppendAllText(Path.Combine(_dir, "screenshots.log"), s + Environment.NewLine);

    private async Task RunAll()
    {
        foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light })
        {
            _settings.Theme = mode;
            _settings.Accent = mode == ThemeMode.Dark ? 0 : 1;
            Theme.Refresh();
            string t = mode == ThemeMode.Dark ? "dark" : "light";

            // Beş tasarımın her biri: normal ve fare üzerindeyken
            foreach (var st in Enum.GetValues<PopupStyle>())
            {
                _settings.PopupStyle = st;
                string n = st.ToString().ToLowerInvariant();
                using (var sp = new PopupForm(_store, _settings))
                {
                    await Capture(sp, 400, 560, $"style-{n}-{t}.png");
                    await Capture(sp, 400, 560, $"style-{n}-hover-{t}.png", hoverRow: 1);
                    sp.CloseForReal();
                }
                var us = new NotificationStore(300);
                FillDemo(us);
                using (var su = new PopupForm(us, _settings))
                {
                    su.DeleteWithUndo(i => i.IsRead);
                    await Capture(su, 400, 560, $"style-{n}-undo-{t}.png");
                    su.CloseForReal();
                }
            }
            _settings.PopupStyle = PopupStyle.Minimal;
            Log($"tasarımlar {t} tamam");

            using (var popup = new PopupForm(_store, _settings) { SourceLabel = "Windows API" })
            {
                await Capture(popup, 400, 560, $"popup-{t}.png");
                await Capture(popup, 400, 560, $"popup-hover-{t}.png", hoverRow: 2);
                await Capture(popup, 380, 400, $"popup-unread-{t}.png", unreadOnly: true);
                popup.SetCollapsed(true);
                await Capture(popup, 400, 58, $"popup-collapsed-{t}.png");
                popup.SetCollapsed(false);
                popup.CloseForReal();
            }
            // Silme sonrası "Geri al" çubuğu
            var undoStore = new NotificationStore(300);
            FillDemo(undoStore);
            using (var undo = new PopupForm(undoStore, _settings) { SourceLabel = "Windows API" })
            {
                undo.DeleteWithUndo(i => i.IsRead);
                await Capture(undo, 380, 420, $"popup-undo-{t}.png");
                undo.CloseForReal();
            }
            using (var empty = new PopupForm(new NotificationStore(10), _settings) { SourceLabel = "Windows API" })
            {
                await Capture(empty, 380, 420, $"popup-empty-{t}.png");
                empty.CloseForReal();
            }

            Log($"popup {t} tamam");
        }

        SaveTraySheet();
        Log("tray tamam");

        await CaptureSettings();
        SelfTestAppRules();
        SelfTestLauncher();
        SelfTestWebApp();
        await SelfTestSettingsProcess();
        await SelfTestWithoutWebView2();
        Log("ÖZ TEST BİTTİ: süreç ayakta");
    }

    /// <summary>
    /// Ayarlar penceresinin ayrı süreçte çalıştığını ve o süreç çökse bile bu sürecin ayakta kaldığını doğrular.
    /// </summary>
    private async Task SelfTestSettingsProcess()
    {
        var normal = await RunSettingsChild("--set-test");
        Check("ayrı süreç, normal", normal.Ready && normal.Failed == null, $"hazır={normal.Ready} hata={normal.Failed}");
        Check("ayrı süreç, ayar iletimi", _lastAppliedSetting == "PlaySound=true", $"ana sürece ulaşan: {_lastAppliedSetting ?? "(yok)"}");

        var crash = await RunSettingsChild("--crash-test");
        Check("ayrı süreç, sert çökme", !crash.Ready && crash.Failed != null, $"hata={crash.Failed}");

        Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", @"C:\yok\webview2");
        try
        {
            var noRuntime = await RunSettingsChild(null);
            Check("ayrı süreç, WebView2 başlatılamıyor", !noRuntime.Ready && noRuntime.Failed != null, $"hata={noRuntime.Failed}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", null);
        }
    }

    /// <summary>Tarayıcı bildirimlerinde site tanıma ve adlandırma kuralları.</summary>
    private void SelfTestAppRules()
    {
        var (title, body, site, _) = Sources.DatabaseNotificationSource.ParseToast(
            "<toast><visual><binding template=\"ToastGeneric\"><text>Yeni e-posta</text><text>Ahmet: Rapor ekte</text>" +
            "<text placement=\"attribution\">posta.kurum.gov.tr</text></binding></visual></toast>");
        Check("kural, XML site satırı", title == "Yeni e-posta" && body == "Ahmet: Rapor ekte" && site == "posta.kurum.gov.tr",
            $"başlık={title} metin={body} site={site}");

        var rules = new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail", Color = 1 } };
        var a = new NotificationItem { AppName = "Microsoft Edge", AppId = "MSEdge", Title = "Yeni e-posta", Body = "Ahmet: Rapor ekte\nvia posta.kurum.gov.tr" };
        AppRuleEngine.Apply(a, rules);
        Check("kural, Edge → Mail", a.AppName == "Mail" && a.AppId == "kural:Mail" && a.Site == "posta.kurum.gov.tr" && a.Body == "Ahmet: Rapor ekte" && a.ColorIndex == 1,
            $"ad={a.AppName} site={a.Site} metin={a.Body} renk={a.ColorIndex}");

        var b = new NotificationItem { AppName = "Microsoft Edge", AppId = "MSEdge", Title = "Hatırlatma", Body = "takvim.kurum.gov.tr" };
        AppRuleEngine.Apply(b, rules);
        Check("kural, eşleşmeyen site", b.AppName == "Microsoft Edge" && b.Site == "takvim.kurum.gov.tr", $"ad={b.AppName} site={b.Site}");

        var c = new NotificationItem { AppName = "Microsoft Edge", AppId = "MSEdge", Title = "Yeni e-posta", Body = "x\nposta.kurum.gov.tr" };
        AppRuleEngine.Apply(c, new List<AppRule> { new() { Match = "edge & posta", Name = "Mail" } });
        Check("kural, & koşulu", c.AppName == "Mail", $"ad={c.AppName}");

        var d = new NotificationItem { AppName = "Ev Notları", AppId = "Notes", Title = "posta.kurum.gov.tr", Body = "" };
        AppRuleEngine.Apply(d, new List<AppRule>());
        Check("kural, tarayıcı olmayanda site ayrılmaz", d.Site == "" && d.Title == "posta.kurum.gov.tr", $"site={d.Site}");

        // Kural kaldırılınca asıl adına dönmeli
        AppRuleEngine.Apply(a, new List<AppRule>());
        Check("kural, kaldırınca geri dönüş", a.AppName == "Microsoft Edge" && a.AppId == "MSEdge", $"ad={a.AppName}");

        Check("kural, ad önerisi", AppRuleEngine.SuggestName(a) == "Posta", $"öneri={AppRuleEngine.SuggestName(a)}");
    }

    /// <summary>Bildirime tıklanınca neyin açılacağı (açmadan, yalnızca çözümleme).</summary>
    private void SelfTestLauncher()
    {
        var (_, _, _, launch) = Sources.DatabaseNotificationSource.ParseToast(
            "<toast activationType=\"protocol\" launch=\"msteams:/l/message/19:abc/123\"><visual><binding template=\"ToastGeneric\"><text>Ayşe</text></binding></visual></toast>");
        Check("aç, toast bağlantısı okunur", launch == "msteams:/l/message/19:abc/123", $"launch={launch}");

        var (_, _, _, launch2) = Sources.DatabaseNotificationSource.ParseToast(
            "<toast launch=\"action=view&amp;id=5\"><visual><binding template=\"ToastGeneric\"><text>X</text></binding></visual></toast>");
        Check("aç, uygulama içi argüman bağlantı sayılmaz", launch2 == "", $"launch={launch2}");

        var none = new List<AppRule>();
        var teams = new NotificationItem { AppName = "Microsoft Teams", AppId = "MSTeams_8wekyb3d8bbwe!MSTeams", Title = "Ayşe", Launch = "msteams:/l/message/19:abc/123" };
        var r1 = AppLauncher.Resolve(teams, none);
        Check("aç, Teams bağlantısı", r1.Kind == LaunchKind.Url && r1.Target.StartsWith("msteams:"), $"{r1.Kind} {r1.Target}");

        var evil = new NotificationItem { AppName = "Kötü", AppId = "Evil.App", Title = "x", Launch = "ms-msdt:/id PCWDiagnostic" };
        var r2 = AppLauncher.Resolve(evil, none);
        Check("aç, güvensiz şema açılmaz (uygulamaya düşer)", r2.Kind == LaunchKind.App && r2.Target == "Evil.App", $"{r2.Kind} {r2.Target}");

        var outlook = new NotificationItem { AppName = "Outlook", AppId = "Microsoft.Office.OUTLOOK.EXE.15", Title = "Fatura" };
        var r3 = AppLauncher.Resolve(outlook, none);
        Check("aç, AUMID ile uygulama", r3.Kind == LaunchKind.App && r3.Target == "Microsoft.Office.OUTLOOK.EXE.15", $"{r3.Kind} {r3.Target}");

        var mail = new NotificationItem { AppName = "Microsoft Edge", AppId = "MSEdge", Title = "Yeni e-posta", Body = "x\nposta.kurum.gov.tr" };
        var rules = new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail", Open = "http://posta.kurum.gov.tr/owa" } };
        AppRuleEngine.Apply(mail, rules);
        var r4 = AppLauncher.Resolve(mail, rules);
        Check("aç, kuraldaki adres", r4.Kind == LaunchKind.Url && r4.Target == "http://posta.kurum.gov.tr/owa", $"{r4.Kind} {r4.Target}");

        var r5 = AppLauncher.Resolve(mail, new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail" } });
        Check("aç, kuralsız adreste site", r5.Kind == LaunchKind.Url && r5.Target == "https://posta.kurum.gov.tr", $"{r5.Kind} {r5.Target}");

        var r6 = AppLauncher.Resolve(mail, new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail", Open = "posta.kurum.gov.tr:8080" } });
        Check("aç, şemasız adrese https eklenir", r6.Kind == LaunchKind.Url && r6.Target == "https://posta.kurum.gov.tr:8080", $"{r6.Kind} {r6.Target}");
    }

    /// <summary>Tarayıcıdan yüklenen masaüstü uygulaması: kısayol okunur, açık pencere bulunur.</summary>
    private void SelfTestWebApp()
    {
        const string appId = "abcdefghijklmnopabcdefghijklmnop";
        var dir = Path.Combine(Path.GetTempPath(), "nw-webapp-test");
        Directory.CreateDirectory(dir);
        var lnk = Path.Combine(dir, "Posta.lnk");
        try
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic sc = sh.CreateShortcut(lnk);
            sc.TargetPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
            sc.Arguments = $"--profile-directory=Default --app-id={appId}";
            sc.Save();
        }
        catch (Exception ex) { Check("uygulama, test kısayolu oluşturulur", false, ex.Message); return; }

        var app = WebApps.ReadShortcut(lnk);
        Check("uygulama, kısayoldan app-id okunur", app?.AppId == appId, $"{app?.Name} {app?.AppId}");
        if (app == null) return;

        var mail = new NotificationItem { AppName = "Microsoft Edge", AppId = "MSEdge", Title = "Yeni e-posta", Body = "x\nposta.kurum.gov.tr" };
        var rules = new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail", Open = "\"" + lnk + "\"" } };
        AppRuleEngine.Apply(mail, rules);
        var r = AppLauncher.Resolve(mail, rules);
        Check("uygulama, kural kısayola gider", r.Kind == LaunchKind.Shortcut && r.Target == lnk, $"{r.Kind} {r.Target}");

        Check("uygulama, kapalıyken pencere bulunmaz", WebApps.FindWindow(app) == IntPtr.Zero, "");
        using var win = new Form { Text = "Posta (test)", ShowInTaskbar = true, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = new Size(300, 200) };
        win.Show();
        Application.DoEvents();
        bool set = WebApps.SetWindowAumid(win.Handle, "MSEdge._crx_" + appId);
        var h = WebApps.FindWindow(app);
        Check("uygulama, açık pencere bulunur", set && h == win.Handle, $"set={set} aumid={WebApps.GetWindowAumid(win.Handle)}");
        File.Delete(lnk);
        var scanned = WebApps.Scan().FirstOrDefault(w => w.AppId == appId);
        Check("uygulama, kısayolsuz açık pencere listelenir", scanned?.ShortcutPath == "app:msedge:" + appId, scanned?.Name ?? "yok");
        var byId = new List<AppRule> { new() { Match = "posta.kurum", Name = "Mail", Open = "app:msedge:" + appId } };
        var rid = AppLauncher.Resolve(mail, byId);
        Check("uygulama, app-id hedefi", rid.Kind == LaunchKind.Shortcut, $"{rid.Kind} {rid.Target}");
        Check("uygulama, app-id ile pencere bulunur", WebApps.FindWindow(WebApps.FromTarget(rid.Target)!) == win.Handle, "");
        bool reset = WebApps.SetWindowAumid(win.Handle, "MSEdge.FarkliBirKimlik");
        bool rc = WebApps.SetWindowRelaunch(win.Handle, "\"C:\\x\\msedge_proxy.exe\" --profile-directory=Default --app-id=" + appId);
        Check("uygulama, yeniden başlatma komutundan pencere bulunur", reset && rc && WebApps.FindWindow(app) == win.Handle, $"reset={reset} rc={rc}");
        Check("uygulama, bulunan pencere öne gelir", WebApps.Focus(win.Handle), "");

        // Kimlik yokken başlıktan bulma (Edge 121 gibi): normal tarayıcı penceresi elenir, ipucu eşleşir
        WebApps.SetWindowAumid(win.Handle, "BaskaBirSey");
        WebApps.SetWindowRelaunch(win.Handle, "yok");
        win.Text = "Posta - Gelen Kutusu (3)";
        using var browserWin = new Form { Text = "posta.kurum.gov.tr - Kişisel - Microsoft\u200b Edge", ShowInTaskbar = true, StartPosition = FormStartPosition.Manual, Location = new Point(360, 40), Size = new Size(300, 200) };
        browserWin.Show();
        Application.DoEvents();
        var self = new[] { System.Diagnostics.Process.GetCurrentProcess().ProcessName };
        Check("uygulama, kimlik yokken başlıktan bulunur",
              WebApps.FindWindowByTitle(new[] { "Posta", "Mail" }, self) == win.Handle, "");
        Check("uygulama, normal tarayıcı penceresi seçilmez",
              WebApps.FindWindowByTitle(new[] { "posta.kurum.gov.tr" }, self) != browserWin.Handle, "");
        browserWin.Close();
        win.Close();
    }

    private async Task<(bool Ready, string? Failed)> RunSettingsChild(string? args)
    {
        var p = new SettingsProcess(new DemoHost(_settings, _store));
        bool ready = false, exited = false;
        string? failed = null;
        p.Ready += (_, _) => ready = true;
        p.Failed += (_, r) => failed = r;
        p.Exited += (_, _) => exited = true;
        var run = p.RunAsync(args);
        for (int i = 0; i < 300 && !ready && failed == null && !exited; i++) await Task.Delay(100);
        if (ready) await Task.Delay(1500); // ayar mesajının gelmesi için
        if (ready) p.Close();
        await Task.WhenAny(run, Task.Delay(15000));
        return (ready, failed);
    }

    private void Check(string name, bool ok, string detail) =>
        Log($"öz test ({name}): {(ok ? "GEÇTİ" : "BAŞARISIZ")} — {detail}");

    /// <summary>
    /// WebView2 yokmuş gibi davran (tarayıcı klasörünü var olmayan bir yere yönlendir) ve
    /// ayarların çökmeden klasik pencereye düştüğünü doğrula.
    /// </summary>
    private async Task SelfTestWithoutWebView2()
    {
        Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", @"C:\yok\webview2");
        try
        {
            bool available = SettingsWindow.TryGetRuntimeVersion(out var v, out var err);
            Log($"öz test: çalışma zamanı algılandı={available} sürüm={v} hata={err?.GetType().Name}");

            // Ön kontrol atlansa bile pencerenin kendisi güvenle yedeğe düşmeli
            var host = new DemoHost(_settings, _store);
            bool failedEvent = false;
            var w = new SettingsWindow(host);
            w.InitializationFailed += (_, ex) => { failedEvent = true; Log("öz test: InitializationFailed -> " + ex.GetType().Name); };
            w.Show();
            for (int i = 0; i < 100 && !failedEvent; i++) await Task.Delay(100);
            await Task.Delay(800);
            Log($"öz test: başarısızlık olayı={failedEvent}, pencere kapandı={w.IsDisposed}");

            // Klasik yedek pencere (uyarı şeridiyle) açılıp kapanabilmeli
            _settings.Theme = ThemeMode.Light;
            Theme.Refresh();
            var f = new SettingsForm(_settings, _store.KnownApps, webView2Missing: false,
                webViewError: "TimeoutException: Ayarlar sayfası 15 saniye içinde yüklenmedi")
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(20, 20)
            };
            f.Show();
            f.Refresh();
            await Task.Delay(600);
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size)); // standart kontroller: üstteki pencerelerden etkilenmez
                bmp.Save(Path.Combine(_dir, "settings-fallback.png"), ImageFormat.Png);
            }
            f.Close();
            await Task.Delay(200);
            Log($"öz test: klasik pencere açıldı ve kapandı (dispose={f.IsDisposed})");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", null);
        }
    }

    private void SaveTraySheet()
    {
        int[] sizes = { 16, 20, 24, 32 };
        var states = new (TrayState State, int Count)[]
        {
            (TrayState.Idle, 0), (TrayState.Unread, 3), (TrayState.Unread, 12), (TrayState.Blink, 3), (TrayState.Paused, 0), (TrayState.Paused, 2)
        };
        const int zoom = 5, cell = 40;
        foreach (var light in new[] { false, true })
        {
            using var sheet = new Bitmap(states.Length * cell * zoom, sizes.Length * cell * zoom);
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(light ? Theme.Hex("#eef0f2") : Theme.Hex("#1f2125"));
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                for (int r = 0; r < sizes.Length; r++)
                for (int c = 0; c < states.Length; c++)
                {
                    int s = sizes[r];
                    using var icon = TrayIconRenderer.Render(s, states[c].State, states[c].Count, light, Theme.AccentFor(0, true));
                    g.DrawImage(icon, new Rectangle(c * cell * zoom + (cell - s) * zoom / 2, r * cell * zoom + (cell - s) * zoom / 2, s * zoom, s * zoom));
                }
            }
            sheet.Save(Path.Combine(_dir, $"tray-icons-{(light ? "light" : "dark")}.png"), ImageFormat.Png);
        }
    }

    private async Task CaptureSettings()
    {
        var host = new DemoHost(_settings, _store);
        using var w = new SettingsWindow(host) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
        w.InitializationFailed += (_, ex) => Log("WebView2 açılamadı: " + ex.Message);
        w.Show();
        var ok = await Task.WhenAny(w.Ready, Task.Delay(30000)) == w.Ready && w.Ready.Result;
        if (!ok) { Log("ayarlar sayfası hazır olmadı"); return; }

        foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light })
        {
            _settings.Theme = mode;
            _settings.Accent = mode == ThemeMode.Dark ? 0 : 1;
            Theme.Refresh();
            string t = mode == ThemeMode.Dark ? "dark" : "light";
            foreach (var page in new[] { "general", "alerts", "popup", "look", "apps", "about" })
            {
                w.PushState(page);
                await Task.Delay(500);
                await w.CaptureAsync(Path.Combine(_dir, $"settings-{page}-{t}.png"));
            }
        }
        Log("ayarlar tamam");
        w.Close();
    }

    /// <summary>Popup'ı ekranda gösterip ekrandan yakalar (gerçek çizim yolu).</summary>
    private async Task Capture(PopupForm popup, int w, int h, string name, bool unreadOnly = false, int hoverRow = -1)
    {
        popup.Location = new Point(40, 40);
        if (!popup.Visible) popup.Show();
        popup.PreparePreview(w, h, unreadOnly, hoverRow);
        popup.Refresh();
        await Task.Delay(350);
        popup.Refresh();
        using var bmp = new Bitmap(popup.Width, popup.Height);
        using (var g = Graphics.FromImage(bmp))
            g.CopyFromScreen(popup.Location, Point.Empty, popup.Size, CopyPixelOperation.SourceCopy);
        bmp.Save(Path.Combine(_dir, name), ImageFormat.Png);
    }

    private static void FillDemo(NotificationStore store)
    {
        var now = DateTime.Now;
        NotificationItem N(string app, string id, string title, string body, TimeSpan ago, bool read) => new()
        {
            Key = Guid.NewGuid().ToString("N"), AppId = id, AppName = app, Title = title, Body = body,
            ArrivedAt = now - ago, IsRead = read
        };
        var items = new[]
        {
            N("Microsoft Teams", "MSTeams_8wekyb3d8bbwe!MSTeams", "Ayşe Yılmaz", "Toplantıyı 15:30'a alabilir miyiz? Sunum dosyasını da kanala yükledim.", TimeSpan.FromMinutes(0.5), false),
            N("Outlook", "Microsoft.Office.OUTLOOK.EXE.15", "Sprint 42 planlama", "Yarın 10:00 – Toplantı odası 3. Gündem: kapasite, öncelikler ve sürüm takvimi.", TimeSpan.FromMinutes(6), false),
            N("Microsoft Edge", "MSEdge", "Bütçe 2027 taslağı", "Ahmet Demir: Son hali ekte, yarına kadar bakabilir misin?\nposta.kurum.gov.tr", TimeSpan.FromMinutes(14), false),
            N("WhatsApp", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "Ev", "Akşam ekmek alır mısın? 🙂", TimeSpan.FromMinutes(23), false),
            N("Microsoft Edge", "MSEdge", "Toplantı daveti", "Perşembe 14:00 · Proje değerlendirme\ntakvim.kurum.gov.tr", TimeSpan.FromHours(3), true),
            N("Google Chrome", "Chrome", "GitHub", "egungor/NotifyWatch: Build #12 başarılı", TimeSpan.FromHours(2), true),
            N("Windows Güvenlik", "Microsoft.Windows.SecurityHealth", "Virüs ve tehdit koruması", "Tarama tamamlandı. Tehdit bulunamadı.", TimeSpan.FromHours(5), true),
            N("Microsoft Teams", "MSTeams_8wekyb3d8bbwe!MSTeams", "Mehmet Kaya", "Dünkü hata kaydını inceledim, düzeltme PR'ı hazır.", TimeSpan.FromHours(26), true),
            N("Outlook", "Microsoft.Office.OUTLOOK.EXE.15", "Fatura hazır", "Kasım ayı faturanız görüntülenmeye hazır.", TimeSpan.FromHours(30), true),
            N("Spotify", "Spotify", "Yeni çalma listesi", "Haftalık keşif listen güncellendi.", TimeSpan.FromDays(4), true),
        };
        foreach (var i in items)
        {
            AppRuleEngine.Apply(i, DemoRules);
            store.RememberApp(i.AppId, i.AppName);
        }
        store.AddRange(items);
    }

    /// <summary>Ekran görüntüleri için sahte ayar yüzü.</summary>
    private sealed class DemoHost : ISettingsHost
    {
        private readonly AppSettings _s;
        private readonly NotificationStore _store;
        public DemoHost(AppSettings s, NotificationStore store) { _s = s; _store = store; }

        private static List<object> WebAppList() => new()
        {
            new { name = "Posta", path = @"C:\Users\demo\Desktop\Posta.lnk" }
        };

        public Dictionary<string, object?> BuildSettingsState() => new()
        {
            ["dark"] = Theme.Current.IsDark,
            ["accentColor"] = Theme.ToHex(Theme.Current.Accent),
            ["startup"] = true,
            ["version"] = TrayAppContext.Version,
            ["dataDir"] = @"C:\Users\Ercan\AppData\Roaming\NotifyWatch",
            ["status"] = new { ok = true, source = "Windows API", paused = false },
            ["stats"] = new { total = _store.Items.Count, unread = _store.UnreadCount },
            ["s"] = _s,
            ["apps"] = _store.KnownApps.Select(kv => new
            {
                id = kv.Key, name = kv.Value,
                count = _store.Items.Count(i => i.AppId == kv.Key)
            }).OrderByDescending(a => a.count).ToList(),
            ["webApps"] = WebAppList(),
            ["sites"] = _store.Items.Where(i => i.Site.Length > 0)
                .GroupBy(i => i.Site)
                .Select(g => new { site = g.Key, via = g.First().OriginalAppName, shownAs = g.First().AppName, count = g.Count(),
                    suggest = AppRuleEngine.SuggestName(g.First()) })
                .ToList()
        };

        public void ApplySetting(string key, JsonElement value) => _lastAppliedSetting = $"{key}={value.GetRawText()}";
        public void SetStartup(bool enabled) { }
        public void SetPaused(bool paused) { }
        public void SetFilterApps(List<string> apps) { }
        public void SetAppRules(List<AppRule> rules) { }
        public void RunAction(string name) { }
    }
}

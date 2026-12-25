using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NotifyWatch.Services;

namespace NotifyWatch.UI;

/// <summary>Ayarlar penceresinin programla konuştuğu yüz (TrayAppContext uygular).</summary>
internal interface ISettingsHost
{
    /// <summary>settings.html'e gönderilecek durum nesnesi ("type":"state" alanı bu sınıfta eklenir).</summary>
    Dictionary<string, object?> BuildSettingsState();
    void ApplySetting(string key, JsonElement value);
    void SetStartup(bool enabled);
    void SetPaused(bool paused);
    void SetFilterApps(List<string> apps);
    void SetAppRules(List<Models.AppRule> rules);
    void RunAction(string name);
}

/// <summary>
/// WebView2 ile settings.html'i gösteren modern ayarlar penceresi (stm32-desk-dashboard ADR-011 ile aynı yaklaşım).
/// Ayarlar değişir değişmez uygulanır; "Kaydet" düğmesi yoktur.
/// </summary>
internal sealed class SettingsWindow : Form
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19, DWMWA_CAPTION_COLOR = 35;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ISettingsHost _host;
    private readonly WebView2 _web;
    private readonly TaskCompletionSource<bool> _ready = new();
    private bool _webReady;
    private bool _failed;
    private string? _page;

    /// <summary>WebView2 başlatılamazsa (çalışma zamanı yoksa) tetiklenir; çağıran yedek pencereyi açar.</summary>
    public event EventHandler<Exception>? InitializationFailed;

    public Task<bool> Ready => _ready.Task;

    /// <summary>
    /// Bilgisayarda kullanılabilir bir WebView2 çalışma zamanı var mı? Pencereyi açmadan önce sorulur;
    /// yoksa doğrudan klasik ayarlar penceresi açılır.
    /// </summary>
    /// <summary>
    /// Kurulum paketiyle gelen sabit sürüm WebView2 klasörü (NotifyWatch.exe'nin yanındaki "WebView2").
    /// Yoksa null: sistemdeki (Evergreen) WebView2 kullanılır.
    /// </summary>
    public static string? BundledRuntimeFolder
    {
        get
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "WebView2");
            return File.Exists(Path.Combine(dir, "msedgewebview2.exe")) ? dir : null;
        }
    }

    public static bool TryGetRuntimeVersion(out string? version, out Exception? error)
    {
        version = null;
        error = null;
        try
        {
            version = CoreWebView2Environment.GetAvailableBrowserVersionString(BundledRuntimeFolder);
            return !string.IsNullOrEmpty(version);
        }
        catch (Exception ex)
        {
            // WebView2RuntimeNotFoundException, DllNotFoundException (WebView2Loader.dll yüklenemedi) vb.
            error = ex;
            return false;
        }
    }

    public SettingsWindow(ISettingsHost host)
    {
        _host = host;
        float scale = DeviceDpi / 96f;

        Text = "NotifyWatch – Ayarlar";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size((int)(1000 * scale), (int)(700 * scale));
        MinimumSize = new Size((int)(820 * scale), (int)(540 * scale));
        BackColor = Theme.Current.Bg;
        ShowInTaskbar = true;

        using (var bmp = TrayIconRenderer.Render(32, TrayState.Blink, 0, false, Theme.Current.Accent))
            Icon = TrayIconRenderer.ToIcon(bmp);

        _web = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Theme.Current.Bg
        };
        Controls.Add(_web);

        Theme.Changed += OnThemeChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBar();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotifyWatch", "WebView2");
            var bundled = BundledRuntimeFolder;
            if (bundled != null) Log.Info("Paket içi WebView2 kullanılıyor: " + bundled);
            var env = await CoreWebView2Environment.CreateAsync(bundled, dataDir);
            await _web.EnsureCoreWebView2Async(env);

            Log.Info("WebView2 hazır: " + _web.CoreWebView2.Environment.BrowserVersionString);

            // Bazı ayarlar eski WebView2 sürümlerinde yoktur (ör. hızlandırıcı tuşlar 92+); biri olmazsa diğerleri yine uygulanır
            var s = _web.CoreWebView2.Settings;
            TrySet("AreDevToolsEnabled", () => s.AreDevToolsEnabled = false);
            TrySet("AreDefaultContextMenusEnabled", () => s.AreDefaultContextMenusEnabled = false);
            TrySet("IsStatusBarEnabled", () => s.IsStatusBarEnabled = false);
            TrySet("IsZoomControlEnabled", () => s.IsZoomControlEnabled = false);
            TrySet("AreBrowserAcceleratorKeysEnabled", () => s.AreBrowserAcceleratorKeysEnabled = false);

            _web.CoreWebView2.WebMessageReceived += OnWebMessage;
            _web.CoreWebView2.ProcessFailed += OnProcessFailed;
            _web.CoreWebView2.NavigationCompleted += (_, a) =>
            {
                if (!a.IsSuccess) Log.Error($"Ayarlar sayfası yüklenemedi: {a.WebErrorStatus}");
            };
            _web.CoreWebView2.NavigateToString(LoadHtml());

            // Sayfa 15 sn içinde "hazırım" demezse boş pencerede bekletme
            await Task.WhenAny(_ready.Task, Task.Delay(15000));
            if (!_ready.Task.IsCompleted)
                FailOver(new TimeoutException("Ayarlar sayfası 15 saniye içinde yüklenmedi"));
            else if (!_failed && _ready.Task.Result)
                Log.Info("Ayarlar penceresi açıldı");
        }
        catch (Exception ex)
        {
            FailOver(ex);
        }
    }

    private static void TrySet(string name, Action set)
    {
        try { set(); }
        catch (Exception ex) { Log.Info($"WebView2 ayarı uygulanamadı ({name}): {ex.GetType().Name}"); }
    }

    /// <summary>WebView2 kullanılamıyor: kaydet, pencereyi gizle, yedek pencereye devret, güvenle kapat.</summary>
    private void FailOver(Exception ex)
    {
        if (_failed) return;
        _failed = true;
        Log.Error("Ayarlar penceresi (WebView2) başlatılamadı; klasik pencereye geçiliyor", ex);
        _ready.TrySetResult(false);
        try { Hide(); } catch { }
        try { InitializationFailed?.Invoke(this, ex); }
        catch (Exception hex) { Log.Error("Yedek ayarlar penceresi açılamadı", hex); }
        BeginInvoke(() =>
        {
            try { Close(); }
            catch (Exception cex) { Log.Error("Ayarlar penceresi kapatılırken hata", cex); }
        });
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log.Error($"WebView2 süreci hata verdi: {e.ProcessFailedKind}, sebep {e.Reason}, çıkış kodu {e.ExitCode}");
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            FailOver(new InvalidOperationException("WebView2 tarayıcı süreci kapandı: " + e.Reason));
        }
        else
        {
            try { _web.Reload(); } catch { }
        }
    }

    private static string LoadHtml()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().First(n => n.EndsWith("settings.html", StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string type = root.GetProperty("type").GetString() ?? "";
            switch (type)
            {
                case "ready":
                    _webReady = true;
                    PushState();
                    _ready.TrySetResult(true);
                    break;
                case "page":
                    _page = root.GetProperty("value").GetString();
                    break;
                case "set":
                    _host.ApplySetting(root.GetProperty("key").GetString() ?? "", root.GetProperty("value").Clone());
                    break;
                case "startup":
                    _host.SetStartup(root.GetProperty("value").GetBoolean());
                    PushState();
                    break;
                case "pause":
                    _host.SetPaused(root.GetProperty("value").GetBoolean());
                    break;
                case "filterApps":
                    var list = root.GetProperty("value").EnumerateArray()
                        .Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                    _host.SetFilterApps(list);
                    break;
                case "appRules":
                    _host.SetAppRules(ParseRules(root.GetProperty("value")));
                    break;
                case "action":
                    _host.RunAction(root.GetProperty("name").GetString() ?? "");
                    break;
            }
        }
        catch
        {
            // Bozuk mesajı yoksay
        }
    }

    public static List<Models.AppRule> ParseRules(JsonElement arr) =>
        arr.EnumerateArray().Select(r => new Models.AppRule
        {
            Match = r.TryGetProperty("Match", out var m) ? m.GetString() ?? "" : "",
            Name = r.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
            Color = r.TryGetProperty("Color", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : -1,
            Open = r.TryGetProperty("Open", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() ?? "" : ""
        }).ToList();

    /// <summary>Güncel durumu sayfaya gönderir. page verilirse o sayfa açılır.</summary>
    public void PushState(string? page = null)
    {
        if (!_webReady || _web.CoreWebView2 == null || IsDisposed) return;
        var state = _host.BuildSettingsState();
        state["type"] = "state";
        state["page"] = page;
        _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(state, JsonOptions));
    }

    /// <summary>Ekran görüntüsü modu: sayfanın görüntüsünü PNG olarak kaydeder.</summary>
    public async Task CaptureAsync(string path)
    {
        if (_web.CoreWebView2 == null) return;
        await using var fs = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        BackColor = Theme.Current.Bg;
        _web.DefaultBackgroundColor = Theme.Current.Bg;
        ApplyTitleBar();
        PushState(_page);
    }

    private void ApplyTitleBar()
    {
        if (!IsHandleCreated) return;
        try
        {
            int dark = Theme.Current.IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));

            if (Environment.OSVersion.Version.Build >= 22000)
            {
                var c = Theme.Current.Panel;
                int colorRef = c.R | (c.G << 8) | (c.B << 16);
                DwmSetWindowAttribute(Handle, DWMWA_CAPTION_COLOR, ref colorRef, sizeof(int));
            }
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Theme.Changed -= OnThemeChanged;
        base.Dispose(disposing);
    }
}

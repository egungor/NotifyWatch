using System.Diagnostics;
using System.Media;
using System.Reflection;
using System.Text.Json;
using NotifyWatch.Models;
using NotifyWatch.Services;
using NotifyWatch.Sources;
using NotifyWatch.UI;
using WinTimer = System.Windows.Forms.Timer;

namespace NotifyWatch;

/// <summary>
/// Uygulamanın kalbi: tray ikonu, bildirim kaynağını yoklama, uyarı (yanıp sönme/ses/popup) mantığı,
/// ayarlar penceresinin programla konuştuğu yüz (ISettingsHost).
/// </summary>
internal sealed class TrayAppContext : ApplicationContext, ISettingsHost
{
    private readonly AppSettings _settings;
    private readonly NotificationStore _store;
    private readonly NotifyIcon _tray;
    private readonly TrayIconRenderer _icons = new();
    private readonly PopupForm _popup;
    private readonly ContextMenuStrip _menu;

    private readonly WinTimer _pollTimer = new();
    private readonly WinTimer _blinkTimer = new() { Interval = 550 };
    private readonly WinTimer _startTimer = new() { Interval = 200 };

    private readonly ToolStripMenuItem _pinItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _sourceItem;

    private readonly List<(string Title, string Text, DateTime At)> _ownBalloons = new();

    private INotificationSource? _source;
    private SettingsProcess? _settingsUi;
    private SettingsForm? _fallbackSettings;
    private bool _polling;
    private bool _firstPoll;
    private int _pollFailures;
    private bool _blinking;
    private bool _blinkOn;
    private bool _paused;
    private bool _forceDatabase;

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public TrayAppContext()
    {
        _settings = AppSettings.Load();
        Theme.Initialize(_settings);

        _store = new NotificationStore(_settings.MaxItems);
        _store.LoadHistory();
        ReapplyRules();

        _popup = new PopupForm(_store, _settings);
        _popup.PinnedChanged += (_, _) => { _pinItem!.Checked = _popup.Pinned; _settings.Save(); _settingsUi?.SendState(); };
        _popup.Acknowledged += (_, _) => StopBlink();
        _popup.SettingsRequested += (_, _) => OpenSettings();
        _popup.LayoutSaved += (_, _) => _settings.Save();
        _popup.IgnoreAppRequested += (_, item) => IgnoreApp(item);
        _popup.RenameRequested += (_, item) => ShowRenameDialog(item);
        _popup.OpenRequested += (_, item) => OpenNotificationApp(item);

        // --- Tray menüsü ---
        _menu = new ContextMenuStrip();
        var showItem = new ToolStripMenuItem("Bildirimleri göster", null, (_, _) => _popup.ShowFromTray());
        _pinItem = new ToolStripMenuItem("Popup'ı sabitle", null, (_, _) => _popup.Pinned = !_popup.Pinned)
        {
            Checked = _settings.PopupPinned
        };
        var readAll = new ToolStripMenuItem("Tümünü okundu say", null, (_, _) => { _store.MarkAllRead(); StopBlink(); });
        _pauseItem = new ToolStripMenuItem("Uyarıları duraklat", null, (_, _) => SetPaused(!_paused));
        var settingsItem = new ToolStripMenuItem("Ayarlar", null, (_, _) => OpenSettings());
        var logItem = new ToolStripMenuItem("Sorun giderme kaydını aç", null, (_, _) => OpenLogFolder());
        _sourceItem = new ToolStripMenuItem("Kaynak: başlatılıyor…") { Enabled = false };
        var exit = new ToolStripMenuItem("Çıkış", null, (_, _) => ExitApp());

        _menu.Items.AddRange(new ToolStripItem[]
        {
            showItem, _pinItem, readAll, new ToolStripSeparator(),
            _pauseItem, settingsItem, logItem, new ToolStripSeparator(),
            _sourceItem, exit
        });
        ModernMenuRenderer.Apply(_menu);
        showItem.Font = new Font(_menu.Font, FontStyle.Bold);

        _tray = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Text = "NotifyWatch",
            Icon = _icons.Get(TrayState.Idle, 0),
            Visible = true
        };
        _tray.MouseClick += OnTrayClick;
        _tray.BalloonTipClicked += (_, _) => _popup.ShowFromTray();

        _store.Changed += (_, _) => { UpdateTray(); _settingsUi?.SendState(); };
        Theme.Changed += (_, _) =>
        {
            _icons.ClearCache();
            ModernMenuRenderer.Apply(_menu);
            UpdateTray();
        };

        // Oturum kapanırken / beklenmedik çıkışta geçmişi kaybetme
        Application.ApplicationExit += (_, _) => { _store.SaveHistory(); _settings.Save(); };
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => { _store.SaveHistory(); _settings.Save(); };

        _pollTimer.Tick += async (_, _) => await PollAsync();
        _blinkTimer.Tick += (_, _) => { _blinkOn = !_blinkOn; UpdateTray(); };

        _startTimer.Tick += async (_, _) =>
        {
            _startTimer.Stop();
            if (_settings.PopupPinned) _popup.ShowPinned();
            await StartSourceAsync();
        };
        _startTimer.Start();

        UpdateTray();
    }

    #region Kaynak ve yoklama

    private static string ShortSourceName(INotificationSource? s) => s switch
    {
        ListenerNotificationSource => "Windows API",
        DatabaseNotificationSource => "Bildirim veritabanı",
        _ => ""
    };

    private async Task StartSourceAsync()
    {
        _pollTimer.Stop();
        _source?.Dispose();
        _source = null;

        INotificationSource? src = null;
        var mode = _settings.Source;

        if (!_forceDatabase && (mode == SourceMode.Auto || mode == SourceMode.Listener))
        {
            var listener = new ListenerNotificationSource();
            if (await listener.InitializeAsync()) src = listener;
            else listener.Dispose();
        }

        if (src is null && (mode == SourceMode.Auto || mode == SourceMode.Database || _forceDatabase))
        {
            var db = new DatabaseNotificationSource();
            if (await db.InitializeAsync()) src = db;
            else db.Dispose();
        }

        _source = src;
        _pollFailures = 0;
        _popup.SourceLabel = ShortSourceName(src);
        _popup.Invalidate();

        if (src is null)
        {
            Log.Error($"Bildirim kaynağı başlatılamadı (mod: {mode})");
            _sourceItem.Text = "Kaynak: kullanılamıyor";
            string hint = mode == SourceMode.Listener
                ? "Ayarlar > Gizlilik > Bildirimler bölümünden bildirim erişimine izin verin ya da kaynağı 'Otomatik' yapın."
                : "Bildirimlere erişilemedi. Ayarlardan farklı bir kaynak deneyin.";
            ShowOwnBalloon("NotifyWatch", hint, ToolTipIcon.Warning);
            UpdateTray();
            _settingsUi?.SendState();
            return;
        }

        Log.Info("Bildirim kaynağı: " + src.Name);
        _sourceItem.Text = "Kaynak: " + ShortSourceName(src);
        _firstPoll = true;
        _pollTimer.Interval = Math.Clamp(_settings.PollIntervalMs, 500, 10000);
        _pollTimer.Start();
        _settingsUi?.SendState();
        await PollAsync();
    }

    private async Task PollAsync()
    {
        if (_polling || _source is null) return;
        _polling = true;
        bool switchToDatabase = false;

        try
        {
            var items = await _source.PollAsync();
            _pollFailures = 0;
            bool baseline = _firstPoll;
            _firstPoll = false;
            HandleIncoming(items, baseline);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("NotifyWatch poll hatası: " + ex);
            if (_pollFailures == 0) Log.Error("Bildirim okunamadı", ex);
            _pollFailures++;
            if (_pollFailures >= 5 && _settings.Source == SourceMode.Auto && _source is ListenerNotificationSource)
                switchToDatabase = true;
        }
        finally
        {
            _polling = false;
        }

        if (switchToDatabase)
        {
            _forceDatabase = true;
            await StartSourceAsync();
        }
    }

    private void HandleIncoming(IReadOnlyList<NotificationItem> items, bool baseline)
    {
        if (items.Count == 0) return;

        _ownBalloons.RemoveAll(b => (DateTime.Now - b.At).TotalSeconds > 30);
        var list = items.Where(i => !IsOwnBalloon(i)).ToList();
        foreach (var i in list)
        {
            AppRuleEngine.Apply(i, _settings.AppRules);
            _store.RememberApp(i.AppId, i.AppName);
        }

        list = list.Where(_settings.IsAllowed).ToList();
        if (list.Count == 0) return;

        if (baseline)
        {
            foreach (var i in list) i.IsRead = true;
            _store.AddRange(list);
            return;
        }

        var added = _store.AddRange(list);
        if (added.Count == 0 || _paused) return;
        Alert(added);
    }

    private bool IsOwnBalloon(NotificationItem n)
    {
        if (n.AppId.Contains("NotifyWatch", StringComparison.OrdinalIgnoreCase)) return true;
        return _ownBalloons.Any(b =>
            string.Equals(n.Title, b.Title, StringComparison.Ordinal) &&
            (string.IsNullOrEmpty(b.Text) || n.Body.StartsWith(b.Text.Split('\n')[0].Trim(), StringComparison.Ordinal)));
    }

    #endregion

    #region Uyarı ve tray

    private void Alert(List<NotificationItem> added)
    {
        if (_settings.BlinkTrayIcon) StartBlink();
        if (_settings.PlaySound) SystemSounds.Asterisk.Play();

        var latest = added.OrderByDescending(i => i.ArrivedAt).First();
        if (_settings.ShowBalloon)
        {
            string text = added.Count > 1
                ? $"{latest.Title}  (+{added.Count - 1} bildirim daha)"
                : string.IsNullOrWhiteSpace(latest.Title) ? latest.Body : latest.Title;
            ShowOwnBalloon(latest.AppName, text, ToolTipIcon.Info);
        }

        if (_popup.Pinned) _popup.FlashHeader();
        else if (_settings.ShowPopupOnNew) _popup.ShowAuto();

        UpdateTray();
    }

    private void ShowOwnBalloon(string title, string text, ToolTipIcon icon)
    {
        if (string.IsNullOrWhiteSpace(title)) title = "NotifyWatch";
        if (string.IsNullOrWhiteSpace(text)) text = " ";
        if (text.Length > 250) text = text[..250] + "…";
        _ownBalloons.Add((title, text, DateTime.Now));
        _tray.ShowBalloonTip(5000, title, text, icon);
    }

    private void StartBlink()
    {
        _blinking = true;
        _blinkOn = true;
        if (!_blinkTimer.Enabled) _blinkTimer.Start();
    }

    private void StopBlink()
    {
        if (!_blinking) return;
        _blinking = false;
        _blinkOn = false;
        _blinkTimer.Stop();
        UpdateTray();
    }

    private void UpdateTray()
    {
        int unread = _store.UnreadCount;
        if (unread == 0 && _blinking)
        {
            _blinking = false;
            _blinkOn = false;
            _blinkTimer.Stop();
        }

        _icons.SettingsAccent = _settings.Accent;
        var state = _paused ? TrayState.Paused
            : _blinking && _blinkOn ? TrayState.Blink
            : unread > 0 ? TrayState.Unread
            : TrayState.Idle;
        _tray.Icon = _icons.Get(state, unread);

        string text;
        if (_source is null) text = "NotifyWatch – kaynak yok";
        else if (_paused) text = $"NotifyWatch – duraklatıldı ({unread} okunmamış)";
        else if (unread == 0) text = "NotifyWatch – yeni bildirim yok";
        else
        {
            var latest = _store.Items.FirstOrDefault(i => !i.IsRead);
            text = $"{unread} okunmamış • son: {latest?.AppName}";
        }
        _tray.Text = text.Length > 63 ? text[..62] + "…" : text;
    }

    private void SetPaused(bool paused)
    {
        _paused = paused;
        _pauseItem.Checked = paused;
        if (paused) StopBlink();
        UpdateTray();
        _settingsUi?.SendState();
    }

    private void OnTrayClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_popup.Visible && !_popup.Pinned && !_popup.IsAutoShown)
        {
            _popup.Hide();
            return;
        }
        if ((DateTime.Now - _popup.LastDeactivateHide).TotalMilliseconds < 400) return;

        _popup.ShowFromTray();
        StopBlink();
    }

    private void IgnoreApp(NotificationItem item)
    {
        if (_settings.Filter == FilterMode.OnlyListed)
        {
            _settings.FilterApps.RemoveAll(a =>
                item.AppName.Contains(a, StringComparison.OrdinalIgnoreCase) ||
                item.AppId.Contains(a, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _settings.Filter = FilterMode.ExceptListed;
            if (!_settings.FilterApps.Contains(item.AppName, StringComparer.OrdinalIgnoreCase))
                _settings.FilterApps.Add(item.AppName);
        }
        _settings.Save();
        _store.RemoveWhere(i => string.Equals(i.AppName, item.AppName, StringComparison.OrdinalIgnoreCase));
        _settingsUi?.SendState();
    }

    #endregion

    #region Ayarlar penceresi (ISettingsHost)

    private void OpenSettings()
    {
        if (_settingsUi is { IsRunning: true }) { _settingsUi.Activate(); return; }
        if (_fallbackSettings is { IsDisposed: false }) { _fallbackSettings.Activate(); return; }

        SettingsWindow.TryGetRuntimeVersion(out var runtimeNow, out _);

        // Daha önce başarısız olan WebView2 değiştiyse (güncellendi ya da paket içi sürüm geldi) yeniden dene
        if (_settings.ClassicSettings && runtimeNow != null && runtimeNow != _settings.ClassicSettingsRuntime)
        {
            Log.Info($"WebView2 değişti ({_settings.ClassicSettingsRuntime ?? "bilinmiyor"} → {runtimeNow}); modern ayarlar yeniden denenecek");
            _settings.ClassicSettings = false;
            _settings.ClassicSettingsReason = null;
            _settings.ClassicSettingsRuntime = null;
            _settings.Save();
        }

        // Bu bilgisayarda modern pencere daha önce başarısız olduysa doğrudan klasik pencere
        if (_settings.ClassicSettings)
        {
            BeginOpenFallbackSettings(webView2Missing: false, _settings.ClassicSettingsReason ?? "Önceki denemede açılamadı.", canRetry: true);
            return;
        }

        if (!SettingsWindow.TryGetRuntimeVersion(out _, out var runtimeError))
        {
            Log.Info($"WebView2 bulunamadı ({runtimeError?.GetType().Name}: {runtimeError?.Message}); klasik ayarlar açılıyor");
            BeginOpenFallbackSettings(webView2Missing: true);
            return;
        }

        // Modern pencere ayrı süreçte: WebView2 yerel kodda çökse bile NotifyWatch ayakta kalır
        var ui = new SettingsProcess(this);
        ui.Failed += (_, reason) =>
        {
            _settings.ClassicSettings = true;
            _settings.ClassicSettingsReason = reason;
            _settings.ClassicSettingsRuntime = runtimeNow;
            _settings.Save();
            BeginOpenFallbackSettings(webView2Missing: false, reason, canRetry: true);
        };
        ui.Exited += (_, _) => { if (ReferenceEquals(_settingsUi, ui)) _settingsUi = null; };
        _settingsUi = ui;
        _ = ui.RunAsync();
    }

    private void RetryModernSettings()
    {
        _settings.ClassicSettings = false;
        _settings.ClassicSettingsReason = null;
        _settings.Save();
        Log.Info("Modern ayarlar penceresi yeniden deneniyor");
        OpenSettings();
    }

    /// <summary>Klasik (WebView2'siz) ayarlar penceresi.</summary>
    private void BeginOpenFallbackSettings(bool webView2Missing, string? error = null, bool canRetry = false)
    {
        if (_fallbackSettings is { IsDisposed: false }) { _fallbackSettings.Activate(); return; }

        SettingsForm dlg;
        try
        {
            dlg = new SettingsForm(_settings, _store.KnownApps, webView2Missing, error,
                canRetry ? RetryModernSettings : null);
        }
        catch (Exception ex)
        {
            Log.Error("Klasik ayarlar penceresi oluşturulamadı", ex);
            MessageBox.Show("Ayarlar penceresi açılamadı.\n\n" + ex.Message + "\n\nKayıt: " + Log.FilePath,
                "NotifyWatch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _fallbackSettings = dlg;
        dlg.FormClosed += (_, _) =>
        {
            // Modsuz pencere kapanınca kendini zaten yok eder; burada Dispose çağrılmaz
            _fallbackSettings = null;
            if (!dlg.Saved) return;
            try
            {
                StartupManager.SetEnabled(dlg.StartWithWindows);
                _popup.Pinned = dlg.WantPinned;
                ReapplyRules();
                AfterSettingsChanged(dlg.SourceChanged);
            }
            catch (Exception ex)
            {
                Log.Error("Klasik ayarlar uygulanamadı", ex);
            }
        };
        dlg.Show();
        dlg.BringToFront();
        dlg.Activate();
        Log.Info("Klasik ayarlar penceresi açıldı" + (error != null ? " (yeni pencere hatası sonrası)" : ""));
    }

    private async void AfterSettingsChanged(bool sourceChanged)
    {
        _store.MaxItems = _settings.MaxItems;
        _pollTimer.Interval = Math.Clamp(_settings.PollIntervalMs, 500, 10000);
        _popup.ApplySettings();
        _pinItem.Checked = _popup.Pinned;
        _settings.Save();
        UpdateTray();
        if (sourceChanged)
        {
            _forceDatabase = false;
            await StartSourceAsync();
        }
    }

    private static List<object> WebAppList()
    {
        try { return WebApps.Scan().Select(a => (object)new { name = a.Name, path = a.ShortcutPath }).ToList(); }
        catch { return new List<object>(); }
    }

    public Dictionary<string, object?> BuildSettingsState()
    {
        var counts = _store.Items
            .GroupBy(i => string.IsNullOrEmpty(i.AppId) ? i.AppName : i.AppId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var apps = _store.KnownApps
            .Select(kv => new { id = kv.Key, name = kv.Value, count = counts.TryGetValue(kv.Key, out var c) ? c : 0 })
            .OrderByDescending(a => a.count).ThenBy(a => a.name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new Dictionary<string, object?>
        {
            ["dark"] = Theme.Current.IsDark,
            ["accentColor"] = Theme.ToHex(Theme.Current.Accent),
            ["startup"] = StartupManager.IsEnabled(),
            ["version"] = Version,
            ["dataDir"] = AppPaths.DataDir,
            ["status"] = new { ok = _source != null, source = ShortSourceName(_source), paused = _paused },
            ["stats"] = new { total = _store.Items.Count, unread = _store.UnreadCount },
            ["s"] = _settings,
            ["apps"] = apps,
            ["webApps"] = WebAppList(),
            ["sites"] = _store.Items.Where(i => i.Site.Length > 0)
                .GroupBy(i => i.Site, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    site = g.Key,
                    via = g.First().OriginalAppName,
                    shownAs = g.First().AppName,
                    count = g.Count(),
                    suggest = AppRuleEngine.SuggestName(g.First())
                })
                .OrderByDescending(x => x.count).ToList()
        };
    }

    public void ApplySetting(string key, JsonElement value)
    {
        bool sourceChanged = false;
        try
        {
            switch (key)
            {
                case nameof(AppSettings.Source):
                    var src = Enum.Parse<SourceMode>(value.GetString()!);
                    sourceChanged = src != _settings.Source;
                    _settings.Source = src;
                    break;
                case nameof(AppSettings.PollIntervalMs): _settings.PollIntervalMs = Math.Clamp(value.GetInt32(), 500, 10000); break;
                case nameof(AppSettings.Filter): _settings.Filter = Enum.Parse<FilterMode>(value.GetString()!); break;
                case nameof(AppSettings.BlinkTrayIcon): _settings.BlinkTrayIcon = value.GetBoolean(); if (!_settings.BlinkTrayIcon) StopBlink(); break;
                case nameof(AppSettings.PlaySound): _settings.PlaySound = value.GetBoolean(); break;
                case nameof(AppSettings.ShowBalloon): _settings.ShowBalloon = value.GetBoolean(); break;
                case nameof(AppSettings.ShowPopupOnNew): _settings.ShowPopupOnNew = value.GetBoolean(); break;
                case nameof(AppSettings.AutoHideSeconds): _settings.AutoHideSeconds = Math.Clamp(value.GetInt32(), 2, 120); break;
                case nameof(AppSettings.PopupPinned): _popup.Pinned = value.GetBoolean(); break;
                case nameof(AppSettings.PopupCollapsed): _popup.SetCollapsed(value.GetBoolean()); break;
                case nameof(AppSettings.PopupStyle):
                    _settings.PopupStyle = Enum.Parse<PopupStyle>(value.GetString()!);
                    Log.Info("Popup tasarımı: " + _settings.PopupStyle);
                    break;
                case nameof(AppSettings.ClickAction):
                    _settings.ClickAction = Enum.Parse<ClickAction>(value.GetString()!);
                    break;
                case nameof(AppSettings.PopupOpacity): _settings.PopupOpacity = Math.Clamp(value.GetDouble(), 0.5, 1.0); break;
                case nameof(AppSettings.MaxItems): _settings.MaxItems = Math.Clamp(value.GetInt32(), 20, 5000); break;
                case nameof(AppSettings.Theme):
                    _settings.Theme = Enum.Parse<ThemeMode>(value.GetString()!);
                    Theme.Refresh();
                    break;
                case nameof(AppSettings.Accent):
                    _settings.Accent = Math.Clamp(value.GetInt32(), 0, Theme.AccentHex.Length - 1);
                    Theme.Refresh();
                    break;
                default:
                    return;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Ayar uygulanamadı ({key}): {ex.Message}");
            return;
        }

        AfterSettingsChanged(sourceChanged);
        _settingsUi?.SendState();
    }

    public void SetStartup(bool enabled) => StartupManager.SetEnabled(enabled);

    void ISettingsHost.SetPaused(bool paused) => SetPaused(paused);

    public void SetAppRules(List<AppRule> rules)
    {
        _settings.AppRules = rules
            .Where(r => r.Match.Trim().Length > 0 && r.Name.Trim().Length > 0)
            .Select(r => new AppRule { Match = r.Match.Trim(), Name = r.Name.Trim(), Color = r.Color, Open = (r.Open ?? "").Trim() })
            .ToList();
        _settings.Save();
        Log.Info($"Adlandırma kuralları güncellendi ({_settings.AppRules.Count} kural)");
        ReapplyRules();
        _settingsUi?.SendState();
    }

    /// <summary>Kuralları geçmişteki bütün bildirimlere yeniden uygular.</summary>
    private void ReapplyRules()
    {
        foreach (var i in _store.Items) AppRuleEngine.Apply(i, _settings.AppRules);
        _store.NotifyChanged();
    }

    /// <summary>Bildirimin uygulamasını / sayfasını açar, okundu sayar; sabit değilse popup'ı kapatır.</summary>
    private void OpenNotificationApp(NotificationItem item)
    {
        _store.MarkRead(item);
        StopBlink();
        if (AppLauncher.Open(item, _settings.AppRules, out var detail))
        {
            Log.Info($"Bildirim açıldı ({item.AppName}) → {detail}");
            if (!_popup.Pinned) _popup.Hide();
        }
        else
        {
            Log.Info($"Bildirim açılamadı ({item.AppName}): {detail}");
            ShowOwnBalloon("NotifyWatch", $"\"{item.AppName}\" açılamadı. Adlandırma kuralına açılacak bir adres ekleyebilirsiniz.", ToolTipIcon.Info);
        }
    }

    private void ShowRenameDialog(NotificationItem item)
    {
        using var dlg = new RenameDialog(item);
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var rule = dlg.Rule;
        var rules = _settings.AppRules
            .Where(r => !string.Equals(r.Match, rule.Match, StringComparison.OrdinalIgnoreCase)).ToList();
        rules.Insert(0, rule);
        if (dlg.OnlyThis)
        {
            _settings.Filter = FilterMode.OnlyListed;
            _settings.FilterApps = new List<string> { rule.Name };
        }
        SetAppRules(rules);
    }

    public void SetFilterApps(List<string> apps)
    {
        _settings.FilterApps = apps.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _settings.Save();
        _settingsUi?.SendState();
    }

    public void RunAction(string name)
    {
        switch (name)
        {
            case "demo":
                AddDemoNotification();
                break;
            case "clearHistory":
                _store.Clear();
                StopBlink();
                break;
            case "resetPosition":
                _popup.ResetPosition();
                break;
            case "openFolder":
                Directory.CreateDirectory(AppPaths.DataDir);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
                break;
            case "openRepo":
                Process.Start(new ProcessStartInfo("https://github.com/egungor/NotifyWatch") { UseShellExecute = true });
                break;
        }
    }

    private void AddDemoNotification()
    {
        var item = new NotificationItem
        {
            Key = "demo:" + Guid.NewGuid().ToString("N"),
            AppId = "NotifyWatch.Demo",
            AppName = "Örnek Uygulama",
            Title = "Bu bir deneme bildirimi",
            Body = "NotifyWatch uyarıları böyle görünür. Okundu saymak için bildirime tıklayın.",
            ArrivedAt = DateTime.Now
        };
        var added = _store.AddRange(new[] { item });
        if (added.Count > 0 && !_paused) Alert(added);
    }

    #endregion

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            var args = File.Exists(Log.FilePath) ? $"/select,\"{Log.FilePath}\"" : $"\"{Log.Dir}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Kayıt klasörü açılamadı", ex);
        }
    }

    private void ExitApp()
    {
        _pollTimer.Stop();
        _blinkTimer.Stop();
        _store.SaveHistory();
        _settings.Save();

        _settingsUi?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        _popup.CloseForReal();
        _popup.Dispose();
        _source?.Dispose();
        _icons.Dispose();

        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pollTimer.Dispose();
            _blinkTimer.Dispose();
            _startTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}

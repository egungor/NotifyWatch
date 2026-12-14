using System.Diagnostics;
using System.Media;
using NotifyWatch.Models;
using NotifyWatch.Services;
using NotifyWatch.Sources;
using NotifyWatch.UI;
using WinTimer = System.Windows.Forms.Timer;

namespace NotifyWatch;

/// <summary>
/// Uygulamanın kalbi: tray ikonu, bildirim kaynağını yoklama, uyarı (yanıp sönme/ses/popup) mantığı.
/// </summary>
internal sealed class TrayAppContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly NotificationStore _store;
    private readonly NotifyIcon _tray;
    private readonly TrayIconRenderer _icons = new();
    private readonly PopupForm _popup;

    private readonly WinTimer _pollTimer = new();
    private readonly WinTimer _blinkTimer = new() { Interval = 550 };
    private readonly WinTimer _startTimer = new() { Interval = 200 };

    private readonly ToolStripMenuItem _showItem;
    private readonly ToolStripMenuItem _pinItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _sourceItem;

    private readonly List<(string Title, string Text, DateTime At)> _ownBalloons = new();

    private INotificationSource? _source;
    private bool _polling;
    private bool _firstPoll;
    private int _pollFailures;
    private bool _blinking;
    private bool _blinkOn;
    private bool _paused;
    private bool _settingsOpen;
    private bool _forceDatabase;

    public TrayAppContext()
    {
        _settings = AppSettings.Load();
        _store = new NotificationStore(_settings.MaxItems);
        _store.LoadHistory();

        _popup = new PopupForm(_store, _settings);
        _popup.PinnedChanged += (_, _) => { _pinItem!.Checked = _popup.Pinned; _settings.Save(); };
        _popup.Acknowledged += (_, _) => StopBlink();
        _popup.SettingsRequested += (_, _) => OpenSettings();
        _popup.LayoutSaved += (_, _) => _settings.Save();
        _popup.IgnoreAppRequested += (_, item) => IgnoreApp(item);

        // --- Tray menüsü ---
        var menu = new ContextMenuStrip();
        _showItem = new ToolStripMenuItem("Bildirimleri göster", null, (_, _) => _popup.ShowFromTray())
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        _pinItem = new ToolStripMenuItem("Popup'ı sabitle (her zaman açık)", null, (_, _) => _popup.Pinned = !_popup.Pinned)
        {
            Checked = _settings.PopupPinned
        };
        var readAll = new ToolStripMenuItem("Tümünü okundu say", null, (_, _) => { _store.MarkAllRead(); StopBlink(); });
        var clear = new ToolStripMenuItem("Geçmişi temizle", null, (_, _) =>
        {
            if (MessageBox.Show("Tüm bildirim geçmişi silinsin mi?", "NotifyWatch",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _store.Clear();
                StopBlink();
            }
        });
        _pauseItem = new ToolStripMenuItem("Uyarıları duraklat", null, (_, _) => TogglePause());
        var settingsItem = new ToolStripMenuItem("Ayarlar...", null, (_, _) => OpenSettings());
        _sourceItem = new ToolStripMenuItem("Kaynak: başlatılıyor...") { Enabled = false };
        var exit = new ToolStripMenuItem("Çıkış", null, (_, _) => ExitApp());

        menu.Items.AddRange(new ToolStripItem[]
        {
            _showItem, _pinItem, new ToolStripSeparator(),
            readAll, clear, new ToolStripSeparator(),
            _pauseItem, settingsItem, _sourceItem, new ToolStripSeparator(),
            exit
        });

        _tray = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Text = "NotifyWatch",
            Icon = _icons.Get(0, false, false),
            Visible = true
        };
        _tray.MouseClick += OnTrayClick;
        _tray.BalloonTipClicked += (_, _) => _popup.ShowFromTray();

        _store.Changed += (_, _) => UpdateTray();

        // Oturum kapanırken / beklenmedik çıkışta geçmişi kaybetme
        Application.ApplicationExit += (_, _) => { _store.SaveHistory(); _settings.Save(); };
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => { _store.SaveHistory(); _settings.Save(); };

        _pollTimer.Tick += async (_, _) => await PollAsync();
        _blinkTimer.Tick += (_, _) => { _blinkOn = !_blinkOn; UpdateTray(); };

        // Mesaj döngüsü başladıktan sonra kaynağı başlat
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

        if (src is null)
        {
            _sourceItem.Text = "Kaynak: kullanılamıyor!";
            string hint = mode == SourceMode.Listener
                ? "Ayarlar > Gizlilik > Bildirimler bölümünden uygulamaların bildirimlere erişimine izin verin ya da kaynağı 'Otomatik' yapın."
                : "Bildirimlere erişilemedi. Ayarlardan farklı bir kaynak deneyin.";
            ShowOwnBalloon("NotifyWatch", hint, ToolTipIcon.Warning);
            UpdateTray();
            return;
        }

        _sourceItem.Text = "Kaynak: " + src.Name;
        _firstPoll = true;
        _pollTimer.Interval = Math.Clamp(_settings.PollIntervalMs, 500, 10000);
        _pollTimer.Start();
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
        foreach (var i in list) _store.RememberApp(i.AppId, i.AppName);

        list = list.Where(_settings.IsAllowed).ToList();
        if (list.Count == 0) return;

        if (baseline)
        {
            // Uygulama açılırken Bildirim Merkezi'nde duranlar: kaydet ama uyarma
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

    #region Uyarı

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

        _tray.Icon = _icons.Get(unread, _blinking && _blinkOn, _paused);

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

    private void TogglePause()
    {
        _paused = !_paused;
        _pauseItem.Checked = _paused;
        if (_paused) StopBlink();
        UpdateTray();
    }

    #endregion

    #region Kullanıcı etkileşimi

    private void OnTrayClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        // Popup açıkken tray'e tıklamak onu kapatır (sabitli değilse)
        if (_popup.Visible && !_popup.Pinned && !_popup.IsAutoShown)
        {
            _popup.Hide();
            return;
        }

        // Tıklama popup'ın odak kaybıyla az önce kapanmasına sebep olduysa tekrar açma
        if ((DateTime.Now - _popup.LastDeactivateHide).TotalMilliseconds < 400) return;

        _popup.ShowFromTray();
        StopBlink();
    }

    private void IgnoreApp(NotificationItem item)
    {
        string key = item.AppName;
        if (_settings.Filter == FilterMode.OnlyListed)
        {
            _settings.FilterApps.RemoveAll(a =>
                item.AppName.Contains(a, StringComparison.OrdinalIgnoreCase) ||
                item.AppId.Contains(a, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _settings.Filter = FilterMode.ExceptListed;
            if (!_settings.FilterApps.Contains(key, StringComparer.OrdinalIgnoreCase))
                _settings.FilterApps.Add(key);
        }
        _settings.Save();
        _store.RemoveWhere(i => string.Equals(i.AppName, item.AppName, StringComparison.OrdinalIgnoreCase));
    }

    private async void OpenSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try
        {
            using var dlg = new SettingsForm(_settings, _store.KnownApps);
            if (dlg.ShowDialog() != DialogResult.OK) return;

            StartupManager.SetEnabled(dlg.StartWithWindows);
            _store.MaxItems = _settings.MaxItems;
            _pollTimer.Interval = Math.Clamp(_settings.PollIntervalMs, 500, 10000);
            _popup.ApplySettings();
            _popup.Pinned = dlg.WantPinned;
            _pinItem.Checked = _popup.Pinned;
            _settings.Save();

            if (dlg.SourceChanged)
            {
                _forceDatabase = false;
                await StartSourceAsync();
            }
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    private void ExitApp()
    {
        _pollTimer.Stop();
        _blinkTimer.Stop();
        _store.SaveHistory();
        _settings.Save();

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

    #endregion
}

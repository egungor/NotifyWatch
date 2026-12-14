using System.Runtime.InteropServices;
using NotifyWatch.Models;
using NotifyWatch.Services;
using WinTimer = System.Windows.Forms.Timer;

namespace NotifyWatch.UI;

/// <summary>
/// Bildirim listesini gösteren, tray yanında açılan pencere.
/// İki çalışma biçimi vardır:
///  • Geçici: tray'e tıklayınca açılır, başka yere tıklayınca kapanır; yeni bildirimde kısa süre görünür.
///  • Sabitlenmiş: her zaman açık ve en üstte kalır, taşınabilir, konumu hatırlanır, başlığa küçültülebilir.
/// </summary>
internal sealed class PopupForm : Form
{
    #region Win32
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    private const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_TOPMOST = 0x00000008, CS_DROPSHADOW = 0x00020000;
    #endregion

    #region Renkler / glifler
    private static readonly Color FrameColor = Color.FromArgb(70, 70, 82);
    private static readonly Color BgColor = Color.FromArgb(30, 30, 34);
    private static readonly Color HeaderColor = Color.FromArgb(44, 44, 52);
    private static readonly Color HeaderFlashColor = Color.FromArgb(190, 100, 0);
    private static readonly Color TextColor = Color.FromArgb(240, 240, 240);
    private static readonly Color SubTextColor = Color.FromArgb(150, 150, 162);
    private static readonly Color AccentColor = Color.FromArgb(255, 170, 0);
    private static readonly Color HoverColor = Color.FromArgb(42, 42, 50);
    private static readonly Color SelectedColor = Color.FromArgb(54, 54, 66);
    private static readonly Color SeparatorColor = Color.FromArgb(48, 48, 56);

    // Segoe MDL2 Assets (Windows 10)
    private const string GlyphPin = "";
    private const string GlyphPinned = "";
    private const string GlyphCheck = "";
    private const string GlyphUp = "";
    private const string GlyphDown = "";
    private const string GlyphClose = "";
    private const string GlyphSettings = "";
    private const string GlyphGrip = "";
    #endregion

    private readonly NotificationStore _store;
    private readonly AppSettings _settings;
    private readonly float _scale;

    private readonly Panel _header;
    private readonly Label _title;
    private readonly Label _pinBtn;
    private readonly Label _collapseBtn;
    private readonly ListBox _list;
    private readonly Label _empty;
    private readonly Panel _footer;
    private readonly Label _footerText;
    private readonly Label _grip;
    private readonly ToolTip _toolTip = new() { InitialDelay = 500, AutoPopDelay = 20000 };
    private readonly ContextMenuStrip _itemMenu = new();

    private readonly Font _appFont = new("Segoe UI", 8f);
    private readonly Font _titleFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font _bodyFont = new("Segoe UI", 9f);
    private readonly Font _glyphFont = new("Segoe MDL2 Assets", 10f);
    private readonly Font _headerFont = new("Segoe UI Semibold", 10f);

    private readonly WinTimer _autoHideTimer = new();
    private readonly WinTimer _topmostTimer = new() { Interval = 3000 };
    private readonly WinTimer _clockTimer = new() { Interval = 30000 };
    private readonly WinTimer _flashTimer = new() { Interval = 220 };

    private bool _autoShown;
    private bool _allowClose;
    private int _flashTicks;
    private int _hoverIndex = -1;
    private int _tooltipIndex = -1;
    private NotificationItem? _menuItem;

    private bool _resizing;
    private Point _resizeStartCursor;
    private Size _resizeStartSize;

    public DateTime LastDeactivateHide { get; private set; } = DateTime.MinValue;
    public bool IsAutoShown => _autoShown && Visible;

    public event EventHandler? PinnedChanged;
    public event EventHandler? Acknowledged;
    public event EventHandler? SettingsRequested;
    public event EventHandler? LayoutSaved;
    public event EventHandler<NotificationItem>? IgnoreAppRequested;

    public PopupForm(NotificationStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
        _scale = DeviceDpi / 96f;

        Text = "NotifyWatch";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        BackColor = FrameColor;
        Padding = new Padding(1);
        MinimumSize = new Size(S(260), S(36));
        Size = new Size(S(Math.Max(260, settings.PopupWidth)), S(Math.Max(160, settings.PopupHeight)));
        Opacity = settings.PopupOpacity;

        // --- Liste ---
        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = BgColor,
            ForeColor = TextColor,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = Math.Min(255, S(70)),
            IntegralHeight = false,
            SelectionMode = SelectionMode.One
        };
        _list.DrawItem += OnDrawItem;
        _list.MouseClick += OnListClick;
        _list.MouseDown += OnListMouseDown;
        _list.MouseMove += OnListMouseMove;
        _list.MouseLeave += (_, _) => SetHover(-1);

        _empty = new Label
        {
            Dock = DockStyle.Fill,
            BackColor = BgColor,
            ForeColor = SubTextColor,
            Font = _bodyFont,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Henüz bildirim yok",
            Visible = false
        };

        // --- Başlık ---
        _header = new Panel { Dock = DockStyle.Top, Height = S(34), BackColor = HeaderColor };
        _title = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = TextColor,
            Font = _headerFont,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(S(10), 0, 0, 0),
            Text = "Bildirimler",
            AutoEllipsis = true
        };
        _header.Controls.Add(_title);

        var closeBtn = MakeGlyphButton(GlyphClose, "Kapat (sabitlenmişse sabitlemeyi kaldırır)", OnCloseClicked);
        _pinBtn = MakeGlyphButton(GlyphPin, "", () => Pinned = !Pinned);
        _collapseBtn = MakeGlyphButton(GlyphUp, "Başlığa küçült / genişlet", () => SetCollapsed(!_settings.PopupCollapsed));
        var readAllBtn = MakeGlyphButton(GlyphCheck, "Tümünü okundu say", () => { _store.MarkAllRead(); Acknowledged?.Invoke(this, EventArgs.Empty); });
        var settingsBtn = MakeGlyphButton(GlyphSettings, "Ayarlar", () => SettingsRequested?.Invoke(this, EventArgs.Empty));
        // Dock=Right: sonra eklenen daha sağda değil, daha solda durur → sağdan sola sırayla ekle
        _header.Controls.Add(closeBtn);
        _header.Controls.Add(_pinBtn);
        _header.Controls.Add(_collapseBtn);
        _header.Controls.Add(readAllBtn);
        _header.Controls.Add(settingsBtn);

        foreach (Control c in new Control[] { _header, _title })
        {
            c.MouseDown += OnHeaderMouseDown;
            c.DoubleClick += (_, _) => SetCollapsed(!_settings.PopupCollapsed);
        }

        // --- Alt bilgi + boyut tutamağı ---
        _footer = new Panel { Dock = DockStyle.Bottom, Height = S(18), BackColor = HeaderColor };
        _footerText = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = SubTextColor,
            Font = _appFont,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(S(8), 0, 0, 0)
        };
        _grip = new Label
        {
            Dock = DockStyle.Right,
            Width = S(18),
            Font = new Font("Segoe MDL2 Assets", 7f),
            ForeColor = SubTextColor,
            Text = GlyphGrip,
            TextAlign = ContentAlignment.BottomRight,
            Cursor = Cursors.SizeNWSE
        };
        _grip.MouseDown += OnGripMouseDown;
        _grip.MouseMove += OnGripMouseMove;
        _grip.MouseUp += OnGripMouseUp;
        _footer.Controls.Add(_footerText);
        _footer.Controls.Add(_grip);

        // Fill önce, kenarlara yapışanlar sonra eklenir
        Controls.Add(_list);
        Controls.Add(_empty);
        Controls.Add(_header);
        Controls.Add(_footer);

        // --- Öğe menüsü ---
        _itemMenu.Items.Add("Okundu işaretle", null, (_, _) => { if (_menuItem != null) _store.MarkRead(_menuItem); });
        _itemMenu.Items.Add("Metni kopyala", null, (_, _) =>
        {
            if (_menuItem != null)
            {
                try { Clipboard.SetText($"{_menuItem.AppName}{Environment.NewLine}{_menuItem.FullText}"); } catch { }
            }
        });
        _itemMenu.Items.Add("Sil", null, (_, _) => { if (_menuItem != null) _store.Remove(_menuItem); });
        _itemMenu.Items.Add(new ToolStripSeparator());
        var ignoreItem = new ToolStripMenuItem("Bu uygulamayı yoksay");
        ignoreItem.Click += (_, _) => { if (_menuItem != null) IgnoreAppRequested?.Invoke(this, _menuItem); };
        _itemMenu.Items.Add(ignoreItem);
        _itemMenu.Opening += (_, e) =>
        {
            if (_menuItem == null) { e.Cancel = true; return; }
            ignoreItem.Text = $"\"{_menuItem.AppName}\" uygulamasını yoksay";
        };

        // --- Zamanlayıcılar ---
        _autoHideTimer.Tick += OnAutoHideTick;
        _topmostTimer.Tick += (_, _) => EnsureTopMost();
        _clockTimer.Tick += (_, _) => _list.Invalidate();
        _clockTimer.Start();
        _flashTimer.Tick += OnFlashTick;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && !Pinned) Hide();
        };

        _store.Changed += (_, _) => RefreshList();
        UpdatePinGlyph();
        ApplyCollapsedLayout();
        RefreshList();
    }

    private int S(int v) => (int)Math.Round(v * _scale);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST; // Alt+Tab ve görev çubuğunda görünmez
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    #region Genel API

    public bool Pinned
    {
        get => _settings.PopupPinned;
        set
        {
            if (_settings.PopupPinned == value) return;
            _settings.PopupPinned = value;
            UpdatePinGlyph();

            if (value)
            {
                _autoShown = false;
                _autoHideTimer.Stop();
                if (!Visible) ShowPinned();
                else
                {
                    _topmostTimer.Start();
                    SaveLayout();
                }
            }
            else
            {
                _topmostTimer.Stop();
            }
            PinnedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Tray ikonuna tıklanınca: etkin pencere olarak açılır.</summary>
    public void ShowFromTray()
    {
        _autoShown = false;
        _autoHideTimer.Stop();

        if (Pinned && _settings.PopupCollapsed) SetCollapsed(false);
        if (!Visible)
        {
            Location = Pinned ? SavedOrDefaultLocation() : DefaultLocation();
            Show();
        }
        Activate();
        EnsureTopMost();
        if (Pinned) _topmostTimer.Start();
        Acknowledged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sabitlenmiş modda (odak çalmadan) göster.</summary>
    public void ShowPinned()
    {
        _autoShown = false;
        Location = SavedOrDefaultLocation();
        if (!Visible) Show();
        EnsureTopMost();
        _topmostTimer.Start();
    }

    /// <summary>Yeni bildirimde, odak çalmadan kısa süreliğine göster.</summary>
    public void ShowAuto()
    {
        if (Pinned) { FlashHeader(); return; }

        if (Visible && !_autoShown)
        {
            FlashHeader(); // Kullanıcı zaten bakıyor
            return;
        }

        _autoShown = true;
        if (!Visible)
        {
            Location = DefaultLocation();
            Show();
        }
        EnsureTopMost();
        FlashHeader();
        _autoHideTimer.Stop();
        _autoHideTimer.Interval = Math.Max(2, _settings.AutoHideSeconds) * 1000;
        _autoHideTimer.Start();
    }

    public void FlashHeader()
    {
        _flashTicks = 8;
        _flashTimer.Start();
    }

    public void ApplySettings()
    {
        Opacity = _settings.PopupOpacity;
        RefreshList();
    }

    public void CloseForReal()
    {
        _allowClose = true;
        Close();
    }

    #endregion

    #region Görünüm

    private Label MakeGlyphButton(string glyph, string tooltip, Action onClick)
    {
        var lbl = new Label
        {
            Dock = DockStyle.Right,
            Width = S(32),
            Font = _glyphFont,
            ForeColor = SubTextColor,
            Text = glyph,
            TextAlign = ContentAlignment.MiddleCenter,
            Cursor = Cursors.Hand
        };
        lbl.MouseEnter += (_, _) => lbl.ForeColor = TextColor;
        lbl.MouseLeave += (_, _) => lbl.ForeColor = lbl == _pinBtn && Pinned ? AccentColor : SubTextColor;
        lbl.Click += (_, _) => onClick();
        if (!string.IsNullOrEmpty(tooltip)) _toolTip.SetToolTip(lbl, tooltip);
        return lbl;
    }

    private void UpdatePinGlyph()
    {
        _pinBtn.Text = Pinned ? GlyphPinned : GlyphPin;
        _pinBtn.ForeColor = Pinned ? AccentColor : SubTextColor;
        _toolTip.SetToolTip(_pinBtn, Pinned
            ? "Sabitlemeyi kaldır"
            : "Sabitle: her zaman açık ve en üstte kalsın");
    }

    private void SetCollapsed(bool collapsed)
    {
        if (_settings.PopupCollapsed == collapsed) return;
        if (collapsed) _settings.PopupHeight = (int)Math.Round(Height / _scale);
        _settings.PopupCollapsed = collapsed;
        ApplyCollapsedLayout();
        RefreshList();
        SaveLayout();
    }

    private void ApplyCollapsedLayout()
    {
        bool c = _settings.PopupCollapsed;
        _footer.Visible = !c;
        _collapseBtn.Text = c ? GlyphDown : GlyphUp;

        if (c)
        {
            _list.Visible = false;
            _empty.Visible = false;
            int bottom = Bottom;
            Height = _header.Height + Padding.Vertical;
            // Ekranın altına yakınsa alt kenarı sabit tut
            if (Visible && bottom > Screen.FromControl(this).WorkingArea.Bottom - S(60))
                Top = bottom - Height;
        }
        else
        {
            int bottom = Bottom;
            Height = S(Math.Max(160, _settings.PopupHeight));
            if (Visible)
            {
                var wa = Screen.FromControl(this).WorkingArea;
                if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, bottom - Height);
            }
        }
    }

    private void RefreshList()
    {
        int top = _list.TopIndex;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var item in _store.Items) _list.Items.Add(item);
        _list.EndUpdate();
        if (_list.Items.Count > 0) _list.TopIndex = Math.Min(top, _list.Items.Count - 1);

        bool empty = _list.Items.Count == 0;
        bool collapsed = _settings.PopupCollapsed;
        _list.Visible = !empty && !collapsed;
        _empty.Visible = empty && !collapsed;

        int unread = _store.UnreadCount;
        if (collapsed && _store.Items.Count > 0 && unread > 0)
        {
            var latest = _store.Items.First(i => !i.IsRead);
            _title.Text = $"{unread} yeni  •  {latest.AppName}: {latest.Title}";
        }
        else
        {
            _title.Text = unread > 0 ? $"Bildirimler  •  {unread} okunmamış" : "Bildirimler";
        }
        _title.ForeColor = unread > 0 ? AccentColor : TextColor;
        _footerText.Text = $"{_store.Items.Count} kayıt  •  sağ tık: seçenekler";
        _hoverIndex = -1;
        _tooltipIndex = -1;
    }

    private void OnDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        var item = (NotificationItem)_list.Items[e.Index];
        var r = e.Bounds;
        var g = e.Graphics;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color bg = selected ? SelectedColor : e.Index == _hoverIndex ? HoverColor : BgColor;
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, r);

        if (!item.IsRead)
        {
            using var accent = new SolidBrush(AccentColor);
            g.FillRectangle(accent, r.X, r.Y + S(8), S(3), r.Height - S(16));
        }

        int x = r.X + S(12);
        int w = r.Width - S(22);
        int y = r.Y + S(6);
        const TextFormatFlags baseFlags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        string time = FormatTime(item.ArrivedAt);
        var timeSize = TextRenderer.MeasureText(g, time, _appFont, Size.Empty, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, time, _appFont, new Rectangle(r.Right - S(10) - timeSize.Width, y, timeSize.Width + S(2), S(16)),
            SubTextColor, baseFlags | TextFormatFlags.Right | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, item.AppName, _appFont, new Rectangle(x, y, w - timeSize.Width - S(8), S(16)),
            item.IsRead ? SubTextColor : AccentColor, baseFlags | TextFormatFlags.NoPadding);

        y += S(18);
        TextRenderer.DrawText(g, item.Title, _titleFont, new Rectangle(x, y, w, S(20)),
            item.IsRead ? Color.FromArgb(200, 200, 205) : TextColor, baseFlags | TextFormatFlags.NoPadding);

        y += S(21);
        if (!string.IsNullOrEmpty(item.Body))
        {
            TextRenderer.DrawText(g, item.Body.Replace(Environment.NewLine, "  ·  "), _bodyFont,
                new Rectangle(x, y, w, S(18)), SubTextColor, baseFlags | TextFormatFlags.NoPadding);
        }

        using var sep = new Pen(SeparatorColor);
        g.DrawLine(sep, r.X + S(10), r.Bottom - 1, r.Right - S(10), r.Bottom - 1);
    }

    private static string FormatTime(DateTime t)
    {
        var now = DateTime.Now;
        var d = now - t;
        if (d.TotalSeconds < 60) return "şimdi";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} dk önce";
        if (t.Date == now.Date) return t.ToString("HH:mm");
        if (t.Date == now.Date.AddDays(-1)) return "dün " + t.ToString("HH:mm");
        return t.ToString("dd.MM.yyyy HH:mm");
    }

    private void SetHover(int index)
    {
        if (index == _hoverIndex) return;
        int old = _hoverIndex;
        _hoverIndex = index;
        if (old >= 0 && old < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(old));
        if (index >= 0 && index < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(index));
    }

    #endregion

    #region Liste etkileşimi

    private void OnListMouseMove(object? sender, MouseEventArgs e)
    {
        int idx = _list.IndexFromPoint(e.Location);
        SetHover(idx);

        if (idx != _tooltipIndex)
        {
            _tooltipIndex = idx;
            if (idx >= 0 && idx < _list.Items.Count)
            {
                var item = (NotificationItem)_list.Items[idx];
                _toolTip.SetToolTip(_list, $"{item.AppName}  —  {item.ArrivedAt:dd.MM.yyyy HH:mm:ss}{Environment.NewLine}{item.FullText}");
            }
            else
            {
                _toolTip.SetToolTip(_list, null);
            }
        }
    }

    private void OnListClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int idx = _list.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= _list.Items.Count) return;
        _store.MarkRead((NotificationItem)_list.Items[idx]);
        Acknowledged?.Invoke(this, EventArgs.Empty);
    }

    private void OnListMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right) return;
        int idx = _list.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= _list.Items.Count) { _menuItem = null; return; }
        _list.SelectedIndex = idx;
        _menuItem = (NotificationItem)_list.Items[idx];
        _itemMenu.Show(_list, e.Location);
    }

    #endregion

    #region Taşıma / boyutlandırma / konum

    private void OnHeaderMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || e.Clicks > 1) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        // Sürükleme bitti (modal döngü döndü)
        SaveLayout();
    }

    private void OnGripMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _resizing = true;
        _resizeStartCursor = Cursor.Position;
        _resizeStartSize = Size;
        _grip.Capture = true;
    }

    private void OnGripMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_resizing) return;
        var p = Cursor.Position;
        Size = new Size(
            Math.Max(S(260), _resizeStartSize.Width + p.X - _resizeStartCursor.X),
            Math.Max(S(120), _resizeStartSize.Height + p.Y - _resizeStartCursor.Y));
    }

    private void OnGripMouseUp(object? sender, MouseEventArgs e)
    {
        if (!_resizing) return;
        _resizing = false;
        _grip.Capture = false;
        SaveLayout();
    }

    private void SaveLayout()
    {
        _settings.PopupWidth = (int)Math.Round(Width / _scale);
        if (!_settings.PopupCollapsed) _settings.PopupHeight = (int)Math.Round(Height / _scale);
        if (Pinned)
        {
            _settings.PopupX = Left;
            _settings.PopupY = Top;
        }
        LayoutSaved?.Invoke(this, EventArgs.Empty);
    }

    private Point DefaultLocation()
    {
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        return new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));
    }

    private Point SavedOrDefaultLocation()
    {
        if (_settings.PopupX is int x && _settings.PopupY is int y)
        {
            var rect = new Rectangle(x, y, Width, Math.Max(Height, S(36)));
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
                return new Point(x, y);
        }
        return DefaultLocation();
    }

    private void EnsureTopMost()
    {
        if (!IsHandleCreated || !Visible) return;
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    #endregion

    #region Olaylar

    private void OnCloseClicked()
    {
        if (Pinned) Pinned = false;
        _autoShown = false;
        Hide();
    }

    private void OnAutoHideTick(object? sender, EventArgs e)
    {
        if (Pinned || !_autoShown) { _autoHideTimer.Stop(); return; }
        if (Bounds.Contains(Cursor.Position) || _itemMenu.Visible) return; // fare üstündeyse bekle
        _autoHideTimer.Stop();
        _autoShown = false;
        Hide();
    }

    private void OnFlashTick(object? sender, EventArgs e)
    {
        _flashTicks--;
        _header.BackColor = _flashTicks % 2 == 1 ? HeaderFlashColor : HeaderColor;
        if (_flashTicks <= 0)
        {
            _flashTimer.Stop();
            _header.BackColor = HeaderColor;
        }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // Otomatik açılmış pencereyle kullanıcı etkileşime girdi → normal geçici moda geç
        if (_autoShown)
        {
            _autoShown = false;
            _autoHideTimer.Stop();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!Pinned && !_autoShown && Visible && !_itemMenu.Visible)
        {
            Hide();
            LastDeactivateHide = DateTime.Now;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _topmostTimer.Stop();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            OnCloseClicked();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _autoHideTimer.Dispose();
            _topmostTimer.Dispose();
            _clockTimer.Dispose();
            _flashTimer.Dispose();
            _toolTip.Dispose();
            _itemMenu.Dispose();
            _appFont.Dispose();
            _titleFont.Dispose();
            _bodyFont.Dispose();
            _glyphFont.Dispose();
            _headerFont.Dispose();
        }
        base.Dispose(disposing);
    }

    #endregion
}

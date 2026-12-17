using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using NotifyWatch.Models;
using NotifyWatch.Services;
using WinTimer = System.Windows.Forms.Timer;

namespace NotifyWatch.UI;

/// <summary>
/// Bildirim listesini gösteren, tray yanında açılan pencere. Tamamı elle çizilir (alt kontrol yok).
///  • Geçici: tray'e tıklayınca açılır, başka yere tıklayınca kapanır; yeni bildirimde kısa süre görünür.
///  • Sabitlenmiş: her zaman açık ve en üstte, taşınabilir, boyutlandırılabilir, başlığa küçültülebilir.
/// </summary>
internal sealed class PopupForm : Form
{
    #region Win32
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, CS_DROPSHADOW = 0x20000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWCP_ROUND = 2;
    private static readonly bool IsWin11 = Environment.OSVersion.Version.Build >= 22000;
    #endregion

    #region Glifler (Segoe Fluent Icons / Segoe MDL2 Assets ortak kod noktaları)
    private const string GPin = "", GPinned = "", GCheckAll = "", GUp = "",
        GDown = "", GClose = "", GSettings = "", GDelete = "\uE74D", GCheck = "\uE73E";
    #endregion

    private enum Hit { None, Drag, ReadAll, Collapse, Pin, Settings, Close, ChipAll, ChipUnread, MarkAll, ClearMenu, Undo, Item, ItemRemove, Thumb, Grip }

    private sealed class Row
    {
        public string? Header;
        public NotificationItem? Item;
        public string Body = "";
        public int Y, H, BodyH;
    }

    private readonly NotificationStore _store;
    private readonly AppSettings _settings;
    private readonly float _scale;

    private readonly List<Row> _rows = new();
    private int _total;
    private int _scroll;
    private bool _unreadOnly;

    private Hit _hover = Hit.None;
    private int _hoverRow = -1;
    private Hit _down = Hit.None;
    private int _downRow = -1;
    private Point _downPoint;
    private bool _thumbDragging;
    private int _thumbStartY, _thumbStartScroll;
    private bool _resizing;
    private Point _resizeStartCursor;
    private Size _resizeStartSize;
    private string? _tip;

    private readonly ToolTip _toolTip = new() { InitialDelay = 450, ReshowDelay = 100, AutoPopDelay = 20000 };
    private readonly ContextMenuStrip _itemMenu = new();
    private NotificationItem? _menuItem;

    private readonly Font _titleFont = new("Segoe UI Semibold", 10.5f);
    private readonly Font _subFont = new("Segoe UI", 8.25f);
    private readonly Font _appFont = new("Segoe UI Semibold", 8.25f);
    private readonly Font _itemTitleFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font _bodyFont = new("Segoe UI", 9f);
    private readonly Font _groupFont = new("Segoe UI Semibold", 7.5f);
    private readonly Font _chipFont = new("Segoe UI", 8.75f);
    private readonly Font _avatarFont = new("Segoe UI Semibold", 10f);
    private readonly Font _emptyTitleFont = new("Segoe UI Semibold", 11f);
    private readonly Font _glyphFont;
    private readonly Font _glyphSmallFont;

    private readonly WinTimer _autoHideTimer = new();
    private readonly WinTimer _topmostTimer = new() { Interval = 3000 };
    private readonly WinTimer _clockTimer = new() { Interval = 30000 };
    private readonly WinTimer _flashTimer = new() { Interval = 230 };
    private readonly WinTimer _undoTimer = new() { Interval = 8000 };
    private readonly ContextMenuStrip _clearMenu = new();
    private List<NotificationItem>? _undoItems;
    private string _undoText = "";
    private int _flashTicks;
    private bool _flashOn;

    private bool _autoShown;
    private bool _allowClose;

    public DateTime LastDeactivateHide { get; private set; } = DateTime.MinValue;
    public bool IsAutoShown => _autoShown && Visible;

    /// <summary>Alt başlıkta gösterilen kaynak adı (ör. "Windows API").</summary>
    public string SourceLabel { get; set; } = "";

    public event EventHandler? PinnedChanged;
    public event EventHandler? Acknowledged;
    public event EventHandler? SettingsRequested;
    public event EventHandler? LayoutSaved;
    public event EventHandler<NotificationItem>? IgnoreAppRequested;
    public event EventHandler<NotificationItem>? RenameRequested;

    public PopupForm(NotificationStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
        _scale = DeviceDpi / 96f;

        string iconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        _glyphFont = new Font(iconFont, 10.5f);
        _glyphSmallFont = new Font(iconFont, 7.5f);

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        Text = "NotifyWatch";
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        MinimumSize = new Size(S(300), S(58));
        Size = new Size(S(Math.Max(300, settings.PopupWidth)), S(Math.Max(220, settings.PopupHeight)));
        Opacity = settings.PopupOpacity;
        BackColor = Theme.Current.Panel;

        BuildItemMenu();
        BuildClearMenu();
        _undoTimer.Tick += (_, _) =>
        {
            if (Visible && Bounds.Contains(Cursor.Position)) return; // fare üzerindeyse bekle
            _undoTimer.Stop();
            _undoItems = null;
            Invalidate();
        };

        _autoHideTimer.Tick += OnAutoHideTick;
        _topmostTimer.Tick += (_, _) => EnsureTopMost();
        _clockTimer.Tick += (_, _) => Invalidate();
        _clockTimer.Start();
        _flashTimer.Tick += OnFlashTick;

        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && !Pinned) Hide(); };

        _store.Changed += OnStoreChanged;
        Theme.Changed += OnThemeChangedEvent;

        ApplyCollapsedLayout();
        Rebuild();
    }

    private int S(int v) => (int)Math.Round(v * _scale);
    private int S(float v) => (int)Math.Round(v * _scale);

    private static bool FontExists(string name)
    {
        using var f = new Font(name, 10f);
        return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindowChrome();
    }

    private void ApplyWindowChrome()
    {
        if (!IsHandleCreated || !IsWin11) return;
        try
        {
            int corner = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            var c = Theme.Current.Line;
            int colorRef = c.R | (c.G << 8) | (c.B << 16);
            DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
        }
        catch { }
    }

    private void OnStoreChanged(object? sender, EventArgs e) { Rebuild(); Invalidate(); }
    private void OnThemeChangedEvent(object? sender, EventArgs e) => OnThemeChanged();

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        BackColor = Theme.Current.Panel;
        ApplyWindowChrome();
        ModernMenuRenderer.Apply(_itemMenu);
        ModernMenuRenderer.Apply(_clearMenu);
        Invalidate();
    }

    #region Genel API

    public bool Pinned
    {
        get => _settings.PopupPinned;
        set
        {
            if (_settings.PopupPinned == value) return;
            _settings.PopupPinned = value;
            if (value)
            {
                _autoShown = false;
                _autoHideTimer.Stop();
                if (!Visible) ShowPinned();
                else { _topmostTimer.Start(); SaveLayout(); }
            }
            else
            {
                _topmostTimer.Stop();
            }
            Invalidate();
            PinnedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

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

    public void ShowPinned()
    {
        _autoShown = false;
        Location = SavedOrDefaultLocation();
        if (!Visible) Show();
        EnsureTopMost();
        _topmostTimer.Start();
    }

    public void ShowAuto()
    {
        if (Pinned || (Visible && !_autoShown)) { FlashHeader(); return; }

        _autoShown = true;
        if (!Visible)
        {
            Location = DefaultLocation();
            Show();
        }
        _scroll = 0;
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
        Rebuild();
        Invalidate();
    }

    public void CloseForReal()
    {
        _allowClose = true;
        Close();
    }

    /// <summary>Ekran görüntüsü modu için: boyutu, filtreyi ve "fare üzerinde" durumunu ayarlar.</summary>
    public void PreparePreview(int width, int height, bool unreadOnly = false, int hoverRow = -1)
    {
        Opacity = 1.0;
        Size = new Size(width, height);
        _unreadOnly = unreadOnly;
        _scroll = 0;
        Rebuild();
        _hover = hoverRow >= 0 ? Hit.Item : Hit.None;
        _hoverRow = hoverRow;
        Invalidate();
    }

    #endregion

    #region Yerleşim

    private int HeaderH => S(56);
    private int ChipsH => S(42);
    private int FooterH => S(30);
    private bool Collapsed => _settings.PopupCollapsed;

    private Rectangle HeaderRect => new(0, 0, ClientSize.Width, HeaderH);
    private Rectangle ChipsRect => new(0, HeaderH, ClientSize.Width, ChipsH);
    private Rectangle FooterRect => new(0, ClientSize.Height - FooterH, ClientSize.Width, FooterH);
    private Rectangle ListRect => new(0, HeaderH + ChipsH, ClientSize.Width,
        Math.Max(0, ClientSize.Height - HeaderH - ChipsH - FooterH));

    private IEnumerable<(Hit Hit, Rectangle R, string Glyph, string Tip)> HeaderButtons()
    {
        int size = S(28), gap = S(2);
        int x = ClientSize.Width - S(10) - size;
        int y = (HeaderH - size) / 2;
        yield return (Hit.Close, new Rectangle(x, y, size, size), GClose, Pinned ? "Kapat (sabitlemeyi kaldırır)" : "Kapat");
        x -= size + gap;
        yield return (Hit.Pin, new Rectangle(x, y, size, size), Pinned ? GPinned : GPin,
            Pinned ? "Sabitlemeyi kaldır" : "Sabitle: her zaman açık ve en üstte kalsın");
        x -= size + gap;
        yield return (Hit.Settings, new Rectangle(x, y, size, size), GSettings, "Ayarlar");
        x -= size + gap;
        yield return (Hit.Collapse, new Rectangle(x, y, size, size), Collapsed ? GDown : GUp,
            Collapsed ? "Genişlet" : "Başlığa küçült");
        x -= size + gap;
        if (Collapsed && _store.UnreadCount > 0)
            yield return (Hit.ReadAll, new Rectangle(x, y, size, size), GCheckAll, "Tümünü okundu say");
    }

    private (Rectangle All, Rectangle Unread) ChipRects()
    {
        int h = S(28);
        int y = ChipsRect.Y + (ChipsH - h) / 2 - S(2);
        int pad = S(14);
        int wAll = TextRenderer.MeasureText("Tümü", _chipFont).Width + pad * 2 - S(6);
        int wUn = TextRenderer.MeasureText(UnreadChipText, _chipFont).Width + pad * 2 - S(6);
        var all = new Rectangle(S(14), y, wAll, h);
        var un = new Rectangle(all.Right + S(6), y, wUn, h);
        return (all, un);
    }

    /// <summary>Filtre satırının sağındaki eylemler: "Tümünü okundu say" ve "Sil" menüsü.</summary>
    private (Rectangle ReadAll, string Label, Rectangle Clear) ActionRects()
    {
        int h = S(28);
        int y = ChipsRect.Y + (ChipsH - h) / 2 - S(2);
        var clear = new Rectangle(ClientSize.Width - S(12) - h, y, h, h);
        var (_, un) = ChipRects();
        int avail = clear.X - S(6) - (un.Right + S(10));
        int iconW = S(16), pad = S(11);

        foreach (var label in new[] { "Tümünü okundu say", "Okundu say", "" })
        {
            int w = label.Length == 0 ? h : TextRenderer.MeasureText(label, _chipFont, Size.Empty, TextFormatFlags.NoPadding).Width + iconW + pad * 2;
            if (w <= avail || label.Length == 0)
                return (new Rectangle(clear.X - S(6) - w, y, w, h), label, clear);
        }
        return (Rectangle.Empty, "", clear);
    }

    private Rectangle UndoRect()
    {
        if (_undoItems == null) return Rectangle.Empty;
        var fr = FooterRect;
        int tw = TextRenderer.MeasureText(_undoText, _subFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        int lw = TextRenderer.MeasureText("Geri al", _appFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        return new Rectangle(S(14) + tw + S(10), fr.Y + S(4), lw + S(12), fr.Height - S(8));
    }

    private string UnreadChipText
    {
        get
        {
            int n = _store.UnreadCount;
            return n > 0 ? $"Okunmamış  {n}" : "Okunmamış";
        }
    }

    private Rectangle GripRect => new(ClientSize.Width - S(18), ClientSize.Height - S(18), S(16), S(16));

    private Rectangle RowRect(Row row)
    {
        var lr = ListRect;
        return new Rectangle(lr.X + S(8), lr.Y + row.Y - _scroll, lr.Width - S(16), row.H);
    }

    private Rectangle RemoveRect(Rectangle rowRect) =>
        new(rowRect.Right - S(8) - S(24), rowRect.Y + S(7), S(24), S(24));

    private Rectangle ThumbRect()
    {
        var lr = ListRect;
        if (_total <= lr.Height || lr.Height <= 0) return Rectangle.Empty;
        int th = Math.Max(S(32), (int)((long)lr.Height * lr.Height / _total));
        int maxScroll = _total - lr.Height;
        int ty = lr.Y + (int)((lr.Height - th) * (_scroll / (double)maxScroll));
        bool wide = _hover == Hit.Thumb || _thumbDragging;
        int w = wide ? S(6) : S(4);
        return new Rectangle(lr.Right - S(5) - w, ty, w, th);
    }

    private int BodyWidth => ListRect.Width - S(16) - S(12) - S(36) - S(12) - S(12);

    private void Rebuild()
    {
        _rows.Clear();
        int y = S(2);
        string? lastGroup = null;
        int bodyW = Math.Max(S(60), BodyWidth);
        int lineH = TextRenderer.MeasureText("Ag", _bodyFont).Height;

        foreach (var item in _store.Items)
        {
            if (_unreadOnly && item.IsRead) continue;

            string group = GroupOf(item.ArrivedAt);
            if (group != lastGroup)
            {
                _rows.Add(new Row { Header = group, Y = y, H = S(28) });
                y += S(28);
                lastGroup = group;
            }

            string body = string.Join("  ·  ", item.Body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            int bodyH = 0;
            if (body.Length > 0)
            {
                var sz = TextRenderer.MeasureText(body, _bodyFont, new Size(bodyW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                bodyH = Math.Min(sz.Height, lineH * 2);
            }

            int h = S(11) + S(17) + S(20) + (bodyH > 0 ? bodyH + S(1) : 0) + S(11);
            h = Math.Max(h, S(60));
            _rows.Add(new Row { Item = item, Body = body, BodyH = bodyH, Y = y, H = h });
            y += h + S(2);
        }

        _total = y + S(8);
        ClampScroll();
    }

    private void ClampScroll()
    {
        int max = Math.Max(0, _total - ListRect.Height);
        _scroll = Math.Clamp(_scroll, 0, max);
    }

    private static string GroupOf(DateTime t)
    {
        var today = DateTime.Today;
        if (t.Date == today) return "BUGÜN";
        if (t.Date == today.AddDays(-1)) return "DÜN";
        if (t.Date > today.AddDays(-7))
            return t.ToString("dddd", new CultureInfo("tr-TR")).ToUpper(new CultureInfo("tr-TR"));
        return "DAHA ESKİ";
    }

    private static string FormatTime(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 60) return "şimdi";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} dk";
        if (t.Date == DateTime.Today) return t.ToString("HH:mm");
        if (t.Date > DateTime.Today.AddDays(-7)) return t.ToString("HH:mm");
        return t.ToString("dd.MM.yy");
    }

    private static string Initials(string name)
    {
        var parts = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Length > 0 && char.IsLetterOrDigit(p[0])).ToList();
        if (parts.Count == 0) return "?";
        if (parts.Count == 1)
        {
            var p = parts[0];
            // "WhatsApp" → "WA", "Outlook" → "O"
            var caps = p.Where(char.IsUpper).Take(2).ToArray();
            return caps.Length == 2 ? new string(caps) : char.ToUpper(p[0]).ToString();
        }
        return $"{char.ToUpper(parts[0][0])}{char.ToUpper(parts[1][0])}";
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Rebuild();
    }

    #endregion

    #region Çizim

    protected override void OnPaintBackground(PaintEventArgs e) { /* OnPaint her şeyi çizer */ }

    protected override void OnPaint(PaintEventArgs e) => PaintAll(e.Graphics);

    private const TextFormatFlags TF = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;

    private void PaintAll(Graphics g)
    {
        var p = Theme.Current;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var bg = new SolidBrush(p.Panel)) g.FillRectangle(bg, ClientRectangle);

        PaintHeader(g, p);

        if (!Collapsed)
        {
            PaintChips(g, p);
            PaintList(g, p);
            PaintFooter(g, p);
        }

        if (!IsWin11)
        {
            using var border = new Pen(p.Line);
            g.SmoothingMode = SmoothingMode.None;
            g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }
    }

    private void PaintHeader(Graphics g, Palette p)
    {
        var hr = HeaderRect;
        if (_flashOn)
        {
            using var fb = new SolidBrush(Theme.Mix(p.Panel, p.Accent, 0.22));
            g.FillRectangle(fb, hr);
        }

        // Vurgu renginde daire içinde zil
        int d = S(32);
        var circle = new Rectangle(S(14), (HeaderH - d) / 2, d, d);
        using (var ab = new SolidBrush(p.Accent)) g.FillEllipse(ab, circle);
        var bellBox = new RectangleF(circle.X + d * 0.2f, circle.Y + d * 0.19f, d * 0.6f, d * 0.6f);
        using (var bell = Glyphs.Bell(bellBox))
        using (var clap = Glyphs.Clapper(bellBox))
        using (var wb = new SolidBrush(p.AccentText))
        {
            g.FillPath(wb, bell);
            g.FillPath(wb, clap);
        }

        int unread = _store.UnreadCount;
        if (unread > 0)
        {
            string t = unread > 99 ? "99+" : unread.ToString();
            var ts = TextRenderer.MeasureText(t, _groupFont, Size.Empty, TextFormatFlags.NoPadding);
            int bh = S(16);
            int bw = Math.Max(bh, ts.Width + S(8));
            var br = new RectangleF(circle.Right - bw * 0.6f, circle.Y - S(4), bw, bh);
            using (var ring = Glyphs.Pill(RectangleF.Inflate(br, S(2), S(2))))
            using (var rb = new SolidBrush(_flashOn ? Theme.Mix(p.Panel, p.Accent, 0.22) : p.Panel))
                g.FillPath(rb, ring);
            using (var pill = Glyphs.Pill(br))
            using (var red = new SolidBrush(p.Badge))
                g.FillPath(red, pill);
            TextRenderer.DrawText(g, t, _groupFont, Rectangle.Round(br), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // Başlık + alt başlık
        int textX = circle.Right + S(12);
        int buttonsLeft = HeaderButtons().Min(b => b.R.X) - S(6);
        int textW = Math.Max(S(40), buttonsLeft - textX);

        string title = "Bildirimler";
        string sub = unread > 0 ? $"{unread} okunmamış" : "Hepsi okundu";
        if (Collapsed && unread > 0)
        {
            var latest = _store.Items.First(i => !i.IsRead);
            title = $"{latest.AppName}: {latest.Title}";
        }
        if (!string.IsNullOrEmpty(SourceLabel)) sub += "  ·  " + SourceLabel;

        TextRenderer.DrawText(g, title, _titleFont, new Rectangle(textX, S(10), textW, S(22)), p.Text, TF);
        TextRenderer.DrawText(g, sub, _subFont, new Rectangle(textX, S(31), textW, S(16)), p.Muted, TF);

        // Düğmeler
        foreach (var b in HeaderButtons())
        {
            bool hover = _hover == b.Hit;
            bool active = b.Hit == Hit.Pin && Pinned;
            if (hover || active)
            {
                using var path = Glyphs.RoundedRect(b.R, S(6));
                using var hb = new SolidBrush(active ? p.AccentSoft : p.Hover);
                g.FillPath(hb, path);
            }
            Color fc = active ? p.Accent : hover ? p.Text : p.Muted;
            if (b.Hit == Hit.Close && hover) fc = p.Badge;
            TextRenderer.DrawText(g, b.Glyph, _glyphFont, b.R, fc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        if (Collapsed && unread > 0)
        {
            // Küçük modda alt kenarda ince vurgu çizgisi
            using var ab = new SolidBrush(p.Accent);
            g.FillRectangle(ab, 0, hr.Bottom - S(2), hr.Width, S(2));
        }
    }

    private void PaintChips(Graphics g, Palette p)
    {
        var (all, un) = ChipRects();
        DrawChip(g, p, all, "Tümü", !_unreadOnly, _hover == Hit.ChipAll);
        DrawChip(g, p, un, UnreadChipText, _unreadOnly, _hover == Hit.ChipUnread);
        PaintActions(g, p);

        using var line = new Pen(p.Line);
        g.SmoothingMode = SmoothingMode.None;
        g.DrawLine(line, 0, ChipsRect.Bottom - 1, ClientSize.Width, ChipsRect.Bottom - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
    }

    private void PaintActions(Graphics g, Palette p)
    {
        var (ra, label, clear) = ActionRects();
        bool enabled = _store.UnreadCount > 0;

        // "Tümünü okundu say": vurgu renginde çerçeveli hap; üzerine gelince dolar
        if (!ra.IsEmpty)
        {
            bool hover = enabled && _hover == Hit.MarkAll;
            using var path = Glyphs.Pill(new RectangleF(ra.X + 0.5f, ra.Y + 0.5f, ra.Width - 1, ra.Height - 1));
            if (hover) { using var fb = new SolidBrush(p.Accent); g.FillPath(fb, path); }
            else if (enabled) { using var sb = new SolidBrush(p.AccentSoft); g.FillPath(sb, path); }
            using (var pen = new Pen(enabled ? p.Accent : p.Line)) g.DrawPath(pen, path);

            Color fc = hover ? p.AccentText : enabled ? p.Accent : Theme.Mix(p.Muted, p.Panel, 0.35);
            if (label.Length == 0)
            {
                TextRenderer.DrawText(g, GCheck, _glyphFont, ra, fc,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            else
            {
                int iconW = S(16), pad = S(11);
                var ir = new Rectangle(ra.X + pad - S(1), ra.Y, iconW, ra.Height);
                TextRenderer.DrawText(g, GCheck, _glyphSmallFont, ir, fc,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                var tr = new Rectangle(ir.Right, ra.Y, ra.Right - pad - ir.Right + S(2), ra.Height);
                TextRenderer.DrawText(g, label, _chipFont, tr, fc,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }

        // Sil menüsü: çöp kutusu ikonu
        bool ch = _hover == Hit.ClearMenu || _clearMenu.Visible;
        bool hasItems = _store.Items.Count > 0;
        using (var path = Glyphs.RoundedRect(new RectangleF(clear.X + 0.5f, clear.Y + 0.5f, clear.Width - 1, clear.Height - 1), S(7)))
        {
            if (ch && hasItems) { using var hb = new SolidBrush(Theme.Mix(p.Panel, p.Badge, 0.12)); g.FillPath(hb, path); }
            using var pen = new Pen(ch && hasItems ? Theme.Mix(p.Line, p.Badge, 0.5) : p.Line);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, GDelete, _glyphFont, clear,
            !hasItems ? Theme.Mix(p.Muted, p.Panel, 0.35) : ch ? p.Badge : p.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void DrawChip(Graphics g, Palette p, Rectangle r, string text, bool selected, bool hover)
    {
        using var path = Glyphs.Pill(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1));
        if (selected)
        {
            using var b = new SolidBrush(p.Accent);
            g.FillPath(b, path);
        }
        else
        {
            if (hover) { using var hb = new SolidBrush(p.Hover); g.FillPath(hb, path); }
            using var pen = new Pen(p.Line);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, text, _chipFont, r, selected ? p.AccentText : p.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    private void PaintList(Graphics g, Palette p)
    {
        var lr = ListRect;
        if (lr.Height <= 0) return;
        var oldClip = g.Clip;
        g.SetClip(lr);

        if (_rows.Count == 0)
        {
            PaintEmpty(g, p, lr);
        }
        else
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                var r = RowRect(row);
                if (r.Bottom < lr.Top) continue;
                if (r.Top > lr.Bottom) break;

                if (row.Header != null)
                {
                    TextRenderer.DrawText(g, row.Header, _groupFont,
                        new Rectangle(r.X + S(10), r.Y + S(10), r.Width - S(20), S(14)), p.Muted, TF);
                    continue;
                }
                PaintItem(g, p, row, r, i);
            }

            var thumb = ThumbRect();
            if (!thumb.IsEmpty)
            {
                using var path = Glyphs.RoundedRect(thumb, thumb.Width / 2f);
                using var tb = new SolidBrush(Color.FromArgb(_hover == Hit.Thumb || _thumbDragging ? 170 : 90, p.Muted));
                g.FillPath(tb, path);
            }
        }

        g.Clip = oldClip;
    }

    private void PaintItem(Graphics g, Palette p, Row row, Rectangle r, int index)
    {
        var item = row.Item!;
        bool hover = (_hover == Hit.Item || _hover == Hit.ItemRemove) && _hoverRow == index;

        Color unreadBg = Theme.Mix(p.Panel, p.Text, p.IsDark ? 0.05 : 0.035);
        Color bg = !item.IsRead
            ? (hover ? Theme.Mix(unreadBg, p.Text, 0.04) : unreadBg)
            : hover ? p.Hover : p.Panel;
        if (bg != p.Panel)
        {
            using var path = Glyphs.RoundedRect(r, S(8));
            using var b = new SolidBrush(bg);
            g.FillPath(b, path);
        }
        if (!item.IsRead)
        {
            // Sol kenarda vurgu çubuğu
            using var bar = Glyphs.RoundedRect(new RectangleF(r.X + S(3), r.Y + S(12), S(3), r.Height - S(24)), S(1.5f));
            using var ab0 = new SolidBrush(p.Accent);
            g.FillPath(ab0, bar);
        }

        // Avatar
        int av = S(36);
        var avr = new Rectangle(r.X + S(12), r.Y + S(12), av, av);
        using (var ab = new SolidBrush(Theme.AvatarColorFor(item))) g.FillEllipse(ab, avr);
        TextRenderer.DrawText(g, Initials(item.AppName), _avatarFont, avr, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        int x = avr.Right + S(12);
        int right = r.Right - S(12);
        int y = r.Y + S(11);

        // Sağ üst: zaman (+ okunmamış noktası) ya da üzerine gelince sil düğmesi
        int metaW;
        if (hover)
        {
            var rr = RemoveRect(r);
            bool rh = _hover == Hit.ItemRemove;
            using (var path = Glyphs.RoundedRect(rr, S(6)))
            using (var hb = new SolidBrush(rh ? Theme.Mix(bg, p.Badge, 0.18) : Theme.Mix(bg, p.Text, 0.07)))
                g.FillPath(hb, path);
            TextRenderer.DrawText(g, GClose, _glyphSmallFont, rr, rh ? p.Badge : p.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            metaW = rr.Width + S(8);
        }
        else
        {
            string time = FormatTime(item.ArrivedAt);
            var ts = TextRenderer.MeasureText(g, time, _subFont, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, time, _subFont, new Rectangle(right - ts.Width, y + S(1), ts.Width + 1, S(16)),
                item.IsRead ? p.Muted : p.Accent, TF);
            metaW = ts.Width + S(6);
            if (!item.IsRead)
            {
                int dot = S(7);
                using var db = new SolidBrush(p.Accent);
                g.FillEllipse(db, right - ts.Width - S(6) - dot, y + S(5), dot, dot);
                metaW += dot + S(6);
            }
        }

        TextRenderer.DrawText(g, item.AppName, _appFont, new Rectangle(x, y, right - x - metaW, S(17)), p.Muted, TF);
        y += S(17);

        Color titleColor = item.IsRead ? Theme.Mix(p.Text, p.Muted, 0.35) : p.Text;
        TextRenderer.DrawText(g, item.Title, _itemTitleFont, new Rectangle(x, y, right - x, S(20)), titleColor, TF);
        y += S(20) + S(1);

        if (row.BodyH > 0)
        {
            TextRenderer.DrawText(g, row.Body, _bodyFont, new Rectangle(x, y, right - x, row.BodyH), p.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }
    }

    private void PaintEmpty(Graphics g, Palette p, Rectangle lr)
    {
        int size = S(56);
        int blockH = size + S(16) + S(22) + S(20);
        int top = lr.Y + Math.Max(S(10), (lr.Height - blockH) / 2);
        var circle = new Rectangle(lr.X + (lr.Width - size) / 2, top, size, size);
        using (var cb = new SolidBrush(p.Hover)) g.FillEllipse(cb, circle);
        var box = RectangleF.Inflate(circle, -size * 0.22f, -size * 0.22f);
        using (var bell = Glyphs.Bell(box))
        using (var clap = Glyphs.Clapper(box))
        using (var pen = new Pen(p.Muted, Math.Max(1.5f, S(2))) { LineJoin = LineJoin.Round })
        using (var mb = new SolidBrush(p.Muted))
        {
            g.DrawPath(pen, bell);
            g.FillPath(mb, clap);
        }

        string title = _unreadOnly && _store.Items.Count > 0 ? "Okunmamış bildirim yok" : "Her şey sakin";
        string hint = _unreadOnly && _store.Items.Count > 0
            ? "Tüm bildirimleri görmek için \"Tümü\"ye geçin."
            : "Yeni bildirimler geldiğinde burada listelenir.";
        int y = circle.Bottom + S(16);
        TextRenderer.DrawText(g, title, _emptyTitleFont, new Rectangle(lr.X, y, lr.Width, S(22)), p.Text,
            TextFormatFlags.HorizontalCenter | TF);
        TextRenderer.DrawText(g, hint, _subFont, new Rectangle(lr.X + S(20), y + S(24), lr.Width - S(40), S(18)), p.Muted,
            TextFormatFlags.HorizontalCenter | TF);
    }

    private void PaintFooter(Graphics g, Palette p)
    {
        var fr = FooterRect;
        using (var line = new Pen(p.Line))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.DrawLine(line, 0, fr.Y, fr.Width, fr.Y);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        if (_undoItems != null)
        {
            TextRenderer.DrawText(g, _undoText, _subFont, new Rectangle(S(14), fr.Y, fr.Width - S(50), fr.Height), p.Text,
                TF | TextFormatFlags.VerticalCenter);
            var ur = UndoRect();
            if (_hover == Hit.Undo)
            {
                using var path = Glyphs.RoundedRect(ur, S(5));
                using var hb = new SolidBrush(p.AccentSoft);
                g.FillPath(hb, path);
            }
            TextRenderer.DrawText(g, "Geri al", _appFont, ur, p.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else
        {
            int total = _store.Items.Count;
            string text = total == 0 ? "Geçmiş boş" : $"{total} kayıt  ·  sağ tık: seçenekler";
            TextRenderer.DrawText(g, text, _subFont, new Rectangle(S(14), fr.Y, fr.Width - S(50), fr.Height), p.Muted,
                TF | TextFormatFlags.VerticalCenter);
        }

        // Boyutlandırma tutamağı: üçgen nokta deseni
        var gr = GripRect;
        using var db = new SolidBrush(_hover == Hit.Grip || _resizing ? p.Text : Theme.Mix(p.Muted, p.Panel, 0.3));
        float dot = Math.Max(2f, S(2.2f));
        float step = S(4.2f);
        for (int row = 0; row < 3; row++)
            for (int col = 0; col <= row; col++)
                g.FillEllipse(db, gr.Right - S(3) - col * step - dot, gr.Bottom - S(3) - (2 - row) * step - dot, dot, dot);
    }

    #endregion

    #region Fare

    private (Hit Hit, int Row) HitTest(Point pt)
    {
        foreach (var b in HeaderButtons())
            if (b.R.Contains(pt)) return (b.Hit, -1);
        if (HeaderRect.Contains(pt)) return (Hit.Drag, -1);
        if (Collapsed) return (Hit.None, -1);

        if (GripRect.Contains(pt)) return (Hit.Grip, -1);
        if (_undoItems != null && UndoRect().Contains(pt)) return (Hit.Undo, -1);

        var (ra, _, clearR) = ActionRects();
        if (!ra.IsEmpty && ra.Contains(pt)) return (_store.UnreadCount > 0 ? Hit.MarkAll : Hit.Drag, -1);
        if (clearR.Contains(pt)) return (_store.Items.Count > 0 ? Hit.ClearMenu : Hit.Drag, -1);

        var (all, un) = ChipRects();
        if (all.Contains(pt)) return (Hit.ChipAll, -1);
        if (un.Contains(pt)) return (Hit.ChipUnread, -1);
        if (ChipsRect.Contains(pt)) return (Hit.Drag, -1);

        var lr = ListRect;
        if (!lr.Contains(pt)) return (Hit.None, -1);

        var thumb = ThumbRect();
        if (!thumb.IsEmpty && Rectangle.Inflate(thumb, S(4), 0).Contains(pt)) return (Hit.Thumb, -1);

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.Item == null) continue;
            var r = RowRect(row);
            if (!r.Contains(pt)) continue;
            if (RemoveRect(r).Contains(pt)) return (Hit.ItemRemove, i);
            return (Hit.Item, i);
        }
        return (Hit.None, -1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_thumbDragging)
        {
            var lr = ListRect;
            var thumb = ThumbRect();
            int track = lr.Height - thumb.Height;
            if (track > 0)
            {
                int maxScroll = _total - lr.Height;
                _scroll = _thumbStartScroll + (int)((Cursor.Position.Y - _thumbStartY) * (maxScroll / (double)track));
                ClampScroll();
                Invalidate();
            }
            return;
        }

        if (_resizing)
        {
            var pc = Cursor.Position;
            Size = new Size(
                Math.Max(S(300), _resizeStartSize.Width + pc.X - _resizeStartCursor.X),
                Math.Max(S(220), _resizeStartSize.Height + pc.Y - _resizeStartCursor.Y));
            return;
        }

        // Başlıktan sürükleme: eşik aşılınca sistemin taşıma döngüsüne devret
        if (e.Button == MouseButtons.Left && _down == Hit.Drag)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - _downPoint.X) > ds.Width || Math.Abs(e.Y - _downPoint.Y) > ds.Height)
            {
                _down = Hit.None;
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                SaveLayout();
            }
            return;
        }

        var (hit, row) = HitTest(e.Location);
        if (hit != _hover || row != _hoverRow)
        {
            _hover = hit;
            _hoverRow = row;
            Cursor = hit switch
            {
                Hit.Grip => Cursors.SizeNWSE,
                Hit.Drag or Hit.None or Hit.Thumb => Cursors.Default,
                _ => Cursors.Hand
            };
            UpdateTooltip();
            Invalidate();
        }
    }

    private void UpdateTooltip()
    {
        string? tip = null;
        foreach (var b in HeaderButtons())
            if (b.Hit == _hover) tip = b.Tip;

        if (_hover == Hit.ItemRemove) tip = "Listeden kaldır";
        else if (_hover == Hit.Item && _hoverRow >= 0 && _rows[_hoverRow].Item is { } it)
            tip = $"{it.AppName}  —  {it.ArrivedAt:dd.MM.yyyy HH:mm:ss}{Environment.NewLine}{it.FullText}" +
                  (it.OriginalAppName.Length > 0 && it.OriginalAppName != it.AppName || it.Site.Length > 0
                      ? $"{Environment.NewLine}{Environment.NewLine}Kaynak: {(it.OriginalAppName.Length > 0 ? it.OriginalAppName : it.AppName)}" +
                        (it.Site.Length > 0 ? $" · {it.Site}" : "")
                      : "");
        else if (_hover == Hit.Grip) tip = "Boyutlandır";
        else if (_hover == Hit.MarkAll) tip = $"{_store.UnreadCount} bildirimi okundu say";
        else if (_hover == Hit.ClearMenu) tip = "Tümünü sil (sağ tık: yalnızca okunmuşlar ya da eskiler)";
        else if (_hover == Hit.Undo) tip = "Silinenleri geri getir";

        if (tip != _tip)
        {
            _tip = tip;
            _toolTip.SetToolTip(this, tip);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_thumbDragging || _resizing) return;
        _hover = Hit.None;
        _hoverRow = -1;
        UpdateTooltip();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var (hit, row) = HitTest(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            if (hit == Hit.ClearMenu)
            {
                var cr = ActionRects().Clear;
                _clearMenu.Show(this, new Point(cr.Right, cr.Bottom + S(4)), ToolStripDropDownDirection.BelowLeft);
                Invalidate();
                return;
            }
            if ((hit == Hit.Item || hit == Hit.ItemRemove) && _rows[row].Item is { } item)
            {
                _menuItem = item;
                _itemMenu.Show(this, e.Location);
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (hit == Hit.Drag && e.Clicks == 2)
        {
            SetCollapsed(!Collapsed);
            _down = Hit.None;
            return;
        }

        _down = hit;
        _downRow = row;
        _downPoint = e.Location;

        if (hit == Hit.Thumb)
        {
            _thumbDragging = true;
            _thumbStartY = Cursor.Position.Y;
            _thumbStartScroll = _scroll;
            Capture = true;
        }
        else if (hit == Hit.Grip)
        {
            _resizing = true;
            _resizeStartCursor = Cursor.Position;
            _resizeStartSize = Size;
            Capture = true;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_thumbDragging) { _thumbDragging = false; Capture = false; Invalidate(); return; }
        if (_resizing) { _resizing = false; Capture = false; SaveLayout(); Invalidate(); return; }
        if (e.Button != MouseButtons.Left) return;

        var (hit, row) = HitTest(e.Location);
        var down = _down;
        _down = Hit.None;
        if (hit != down || row != _downRow) return;

        switch (hit)
        {
            case Hit.Close: OnCloseClicked(); break;
            case Hit.Pin: Pinned = !Pinned; break;
            case Hit.Settings: SettingsRequested?.Invoke(this, EventArgs.Empty); break;
            case Hit.Collapse: SetCollapsed(!Collapsed); break;
            case Hit.ReadAll:
                _store.MarkAllRead();
                Acknowledged?.Invoke(this, EventArgs.Empty);
                break;
            case Hit.ChipAll: _unreadOnly = false; _scroll = 0; Rebuild(); Invalidate(); break;
            case Hit.ChipUnread: _unreadOnly = true; _scroll = 0; Rebuild(); Invalidate(); break;
            case Hit.MarkAll:
                _store.MarkAllRead();
                Acknowledged?.Invoke(this, EventArgs.Empty);
                break;
            case Hit.ClearMenu:
                // Tek tıkla hepsini sil; alt bilgide birkaç saniye "Geri al" çıkar
                DeleteWithUndo(_ => true);
                break;
            case Hit.Undo:
                UndoDelete();
                break;
            case Hit.Item:
                if (_rows[row].Item is { } it)
                {
                    _store.MarkRead(it);
                    Acknowledged?.Invoke(this, EventArgs.Empty);
                }
                break;
            case Hit.ItemRemove:
                if (_rows[row].Item is { } rm) _store.Remove(rm);
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Collapsed) return;
        _scroll -= e.Delta / 120 * S(56);
        ClampScroll();
        var (hit, row) = HitTest(PointToClient(Cursor.Position));
        _hover = hit; _hoverRow = row;
        Invalidate();
    }

    #endregion

    #region Menü

    private void BuildClearMenu()
    {
        var read = new ToolStripMenuItem("Okunmuşları sil");
        read.Click += (_, _) => DeleteWithUndo(i => i.IsRead);
        var old = new ToolStripMenuItem("Bugünden öncekileri sil");
        old.Click += (_, _) => DeleteWithUndo(i => i.ArrivedAt.Date < DateTime.Today);
        var all = new ToolStripMenuItem("Tümünü sil");
        all.Click += (_, _) => DeleteWithUndo(_ => true);

        _clearMenu.Items.AddRange(new ToolStripItem[] { read, old, new ToolStripSeparator(), all });
        _clearMenu.Opening += (_, _) =>
        {
            int nRead = _store.Items.Count(i => i.IsRead);
            int nOld = _store.Items.Count(i => i.ArrivedAt.Date < DateTime.Today);
            int nAll = _store.Items.Count;
            read.Text = $"Okunmuşları sil  ({nRead})"; read.Enabled = nRead > 0;
            old.Text = $"Bugünden öncekileri sil  ({nOld})"; old.Enabled = nOld > 0;
            all.Text = $"Tümünü sil  ({nAll})"; all.Enabled = nAll > 0;
        };
        _clearMenu.Closed += (_, _) => Invalidate();
        ModernMenuRenderer.Apply(_clearMenu);
    }

    /// <summary>Siler ve alt bilgide birkaç saniye "Geri al" gösterir.</summary>
    public void DeleteWithUndo(Func<NotificationItem, bool> predicate)
    {
        var removed = _store.RemoveWhere(predicate);
        if (removed.Count == 0) return;
        _undoItems = removed;
        _undoText = removed.Count == 1 ? "1 bildirim silindi" : $"{removed.Count} bildirim silindi";
        _undoTimer.Stop();
        _undoTimer.Start();
        Acknowledged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private void UndoDelete()
    {
        if (_undoItems == null) return;
        var items = _undoItems;
        _undoItems = null;
        _undoTimer.Stop();
        _store.Restore(items);
        Invalidate();
    }

    private void BuildItemMenu()
    {
        var read = new ToolStripMenuItem("Okundu işaretle", null, (_, _) => { if (_menuItem != null) _store.MarkRead(_menuItem); });
        var copy = new ToolStripMenuItem("Metni kopyala", null, (_, _) =>
        {
            if (_menuItem == null) return;
            try { Clipboard.SetText($"{_menuItem.AppName}{Environment.NewLine}{_menuItem.FullText}"); } catch { }
        });
        var remove = new ToolStripMenuItem("Listeden kaldır", null, (_, _) => { if (_menuItem != null) _store.Remove(_menuItem); });
        var rename = new ToolStripMenuItem("Farklı adla göster…");
        rename.Click += (_, _) => { if (_menuItem != null) RenameRequested?.Invoke(this, _menuItem); };
        var ignore = new ToolStripMenuItem("Bu uygulamayı yoksay");
        ignore.Click += (_, _) => { if (_menuItem != null) IgnoreAppRequested?.Invoke(this, _menuItem); };

        _itemMenu.Items.AddRange(new ToolStripItem[] { read, copy, remove, new ToolStripSeparator(), rename, ignore });
        _itemMenu.Opening += (_, e) =>
        {
            if (_menuItem == null) { e.Cancel = true; return; }
            read.Enabled = !_menuItem.IsRead;
            ignore.Text = $"\"{_menuItem.AppName}\" uygulamasını yoksay";
            rename.Text = _menuItem.Site.Length > 0
                ? $"\"{_menuItem.Site}\" bildirimlerini farklı adla göster…"
                : $"\"{_menuItem.AppName}\" bildirimlerini farklı adla göster…";
        };
        ModernMenuRenderer.Apply(_itemMenu);
    }

    #endregion

    #region Konum / boyut

    public void SetCollapsed(bool collapsed)
    {
        if (_settings.PopupCollapsed == collapsed) return;
        if (collapsed) _settings.PopupHeight = (int)Math.Round(Height / _scale);
        _settings.PopupCollapsed = collapsed;
        ApplyCollapsedLayout();
        Invalidate();
        SaveLayout();
    }

    private void ApplyCollapsedLayout()
    {
        int bottom = Bottom;
        bool nearBottom = Visible && bottom > Screen.FromControl(this).WorkingArea.Bottom - S(80);
        if (_settings.PopupCollapsed)
        {
            Height = HeaderH;
            if (nearBottom) Top = bottom - Height;
        }
        else
        {
            Height = S(Math.Max(220, _settings.PopupHeight));
            if (Visible)
            {
                var wa = Screen.FromControl(this).WorkingArea;
                if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, bottom - Height);
            }
        }
        Rebuild();
    }

    public void ResetPosition()
    {
        _settings.PopupX = null;
        _settings.PopupY = null;
        if (Visible) Location = DefaultLocation();
        LayoutSaved?.Invoke(this, EventArgs.Empty);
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
            var rect = new Rectangle(x, y, Width, Math.Max(Height, HeaderH));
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
        if (Bounds.Contains(Cursor.Position) || _itemMenu.Visible || _clearMenu.Visible) return;
        _autoHideTimer.Stop();
        _autoShown = false;
        Hide();
    }

    private void OnFlashTick(object? sender, EventArgs e)
    {
        _flashTicks--;
        _flashOn = _flashTicks > 0 && _flashTicks % 2 == 1;
        if (_flashTicks <= 0) _flashTimer.Stop();
        Invalidate(HeaderRect);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_autoShown)
        {
            _autoShown = false;
            _autoHideTimer.Stop();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!Pinned && !_autoShown && Visible && !_itemMenu.Visible && !_clearMenu.Visible)
        {
            Hide();
            LastDeactivateHide = DateTime.Now;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) _topmostTimer.Stop();
        else { _hover = Hit.None; _hoverRow = -1; }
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
            _store.Changed -= OnStoreChanged;
            Theme.Changed -= OnThemeChangedEvent;
            _autoHideTimer.Dispose();
            _topmostTimer.Dispose();
            _clockTimer.Dispose();
            _flashTimer.Dispose();
            _undoTimer.Dispose();
            _clearMenu.Dispose();
            _toolTip.Dispose();
            _itemMenu.Dispose();
            foreach (var f in new[] { _titleFont, _subFont, _appFont, _itemTitleFont, _bodyFont, _groupFont,
                         _chipFont, _avatarFont, _emptyTitleFont, _glyphFont, _glyphSmallFont })
                f.Dispose();
        }
        base.Dispose(disposing);
    }

    #endregion
}

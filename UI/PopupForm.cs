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

    private enum Hit { None, Drag, ReadAll, Clear, Collapse, Pin, Settings, Close, SegAll, SegNew, Item, ItemRemove, Group, GroupRemove, Tile, Undo, Thumb, Grip }

    private enum BlockKind { Day, Item, Group, WellItem }

    /// <summary>Kaydırılan içerikteki bir satır/kart/grup (Y, H içerik koordinatında).</summary>
    private sealed class Block
    {
        public BlockKind Kind;
        public string Label = "";
        public NotificationItem? Item;
        public List<NotificationItem>? Items;
        public bool Expanded;
        public int Y, H;
    }

    /// <summary>Izgara tasarımındaki bir uygulama simgesi.</summary>
    private sealed class Tile
    {
        public string Key = "";
        public NotificationItem Latest = null!;
        public int Count, Unread;
        public Rectangle Rect;
    }

    private readonly NotificationStore _store;
    private readonly AppSettings _settings;
    private readonly float _scale;

    private readonly List<Block> _blocks = new();
    private readonly List<Tile> _tiles = new();
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    private string? _gridSel;
    private int _wellTop, _wellBottom;
    private int _total;
    private int _scroll;
    private bool _unreadOnly;

    private Hit _hover = Hit.None;
    private int _hoverIdx = -1;
    private Hit _down = Hit.None;
    private int _downIdx = -1;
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

    private readonly Font _fTitle = new("Segoe UI Semibold", 10f);
    private readonly Font _fTitleRead = new("Segoe UI", 10f);
    private readonly Font _fBody = new("Segoe UI", 9.25f);
    private readonly Font _fSmall = new("Segoe UI", 8.5f);
    private readonly Font _fSmallBold = new("Segoe UI Semibold", 8.5f);
    private readonly Font _fCaps = new("Segoe UI Semibold", 7.5f);
    private readonly Font _fHead = new("Segoe UI Semibold", 11.5f);
    private readonly Font _fHeadBig = new("Segoe UI", 19f, FontStyle.Bold);
    private readonly Font _fHeadDay = new("Segoe UI", 15f, FontStyle.Bold);
    private readonly Font _fSeg = new("Segoe UI Semibold", 9f);
    private readonly Font _fEmpty = new("Segoe UI Semibold", 11f);
    private readonly Dictionary<int, Font> _avatarFonts = new();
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
    /// <summary>Bildirimin uygulamasını / sayfasını açma isteği (tıklama ya da menü).</summary>
    public event EventHandler<NotificationItem>? OpenRequested;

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
        _hover = Hit.None;
        _hoverIdx = -1;
        if (hoverRow >= 0)
        {
            var idxs = Enumerable.Range(0, _blocks.Count).Where(i => _blocks[i].Kind != BlockKind.Day).ToList();
            if (hoverRow < idxs.Count)
            {
                _hoverIdx = idxs[hoverRow];
                _hover = _blocks[_hoverIdx].Kind == BlockKind.Group ? Hit.Group : Hit.Item;
            }
        }
        Invalidate();
    }

    #endregion

    #region Yerleşim

    private PopupStyle Style => _settings.PopupStyle;
    private bool Collapsed => _settings.PopupCollapsed;
    private int HeaderH => S(58);

    private Rectangle HeaderRect => new(0, 0, ClientSize.Width, HeaderH);
    private Rectangle ContentRect => new(0, HeaderH, ClientSize.Width, Math.Max(0, ClientSize.Height - HeaderH));

    /// <summary>Kartlar ve Yığınlar koyu zemin üzerinde kartlar; diğerleri düz panel.</summary>
    private Color BackFor(Palette p) => Style is PopupStyle.Cards or PopupStyle.Stacks && !Collapsed ? p.Bg : p.Panel;

    private int UnreadCount => _store.UnreadCount;

    private IEnumerable<(Hit Hit, Rectangle R, string Glyph, string Tip)> HeaderButtons()
    {
        int size = S(32);
        int x = ClientSize.Width - S(8) - size;
        int y = (HeaderH - size) / 2;
        bool full = Style != PopupStyle.Cards || Collapsed;

        yield return (Hit.Close, new Rectangle(x, y, size, size), GClose, Pinned ? "Kapat (sabitlemeyi kaldırır)" : "Kapat");
        x -= size;
        if (full)
        {
            yield return (Hit.Settings, new Rectangle(x, y, size, size), GSettings, "Ayarlar");
            x -= size;
        }
        yield return (Hit.Pin, new Rectangle(x, y, size, size), Pinned ? GPinned : GPin,
            Pinned ? "Sabitlemeyi kaldır" : "Sabitle: her zaman açık ve en üstte kalsın");
        x -= size;
        if (Pinned)
        {
            yield return (Hit.Collapse, new Rectangle(x, y, size, size), Collapsed ? GDown : GUp,
                Collapsed ? "Genişlet" : "Başlığa küçült");
            x -= size;
        }
        if (full)
        {
            yield return (Hit.Clear, new Rectangle(x, y, size, size), GDelete, "Tümünü sil (sağ tık: yalnızca okunmuşlar ya da eskiler)");
            x -= size;
            yield return (Hit.ReadAll, new Rectangle(x, y, size, size), GCheckAll, "Tümünü okundu say");
        }
    }

    private int ButtonsLeft => HeaderButtons().Min(b => b.R.X);

    /// <summary>Kartlar tasarımındaki "Tümü / Yeni" seçicisi.</summary>
    private (Rectangle All, Rectangle New, Rectangle Box) SegRects()
    {
        if (Style != PopupStyle.Cards || Collapsed) return (Rectangle.Empty, Rectangle.Empty, Rectangle.Empty);
        int h = S(30), w = S(52);
        int right = ButtonsLeft - S(6);
        var box = new Rectangle(right - w * 2 - S(6), (HeaderH - h) / 2, w * 2 + S(6), h);
        var all = new Rectangle(box.X + S(3), box.Y + S(3), w, h - S(6));
        var nw = new Rectangle(all.Right, all.Y, w, all.Height);
        return (all, nw, box);
    }

    /// <summary>Kartlar tasarımında alttaki yüzen eylem çubuğu.</summary>
    private (Rectangle Bar, Rectangle ReadAll, Rectangle Clear, Rectangle Settings) BarRects()
    {
        if (Style != PopupStyle.Cards || Collapsed) return default;
        int h = S(36), pad = S(6), gap = S(6);
        int readW = TextRenderer.MeasureText("Tümünü oku", _fSeg, Size.Empty, TextFormatFlags.NoPadding).Width + S(14 + 18 + 8 + 14);
        int w = pad + readW + gap + h + gap + h + pad;
        var bar = new Rectangle((ClientSize.Width - w) / 2, ClientSize.Height - S(16) - h - pad * 2, w, h + pad * 2);
        var read = new Rectangle(bar.X + pad, bar.Y + pad, readW, h);
        var clear = new Rectangle(read.Right + gap, read.Y, h, h);
        var set = new Rectangle(clear.Right + gap, read.Y, h, h);
        return (bar, read, clear, set);
    }

    private Rectangle UndoRect()
    {
        if (_undoItems == null || Collapsed) return Rectangle.Empty;
        int tw = TextRenderer.MeasureText(_undoText, _fSmall, Size.Empty, TextFormatFlags.NoPadding).Width;
        int lw = TextRenderer.MeasureText("Geri al", _fSmallBold, Size.Empty, TextFormatFlags.NoPadding).Width;
        int w = S(16) + tw + S(14) + lw + S(16), h = S(34);
        int bottom = Style == PopupStyle.Cards ? BarRects().Bar.Y - S(8) : ClientSize.Height - S(14);
        return new Rectangle((ClientSize.Width - w) / 2, bottom - h, w, h);
    }

    private Rectangle GripRect => new(ClientSize.Width - S(16), ClientSize.Height - S(16), S(14), S(14));

    /// <summary>İçerik koordinatındaki bir dikdörtgeni pencere koordinatına çevirir.</summary>
    private Rectangle ToScreen(int x, int y, int w, int h) => new(x, ContentRect.Y + y - _scroll, w, h);

    private Rectangle BlockRect(Block b)
    {
        int mx = Style switch { PopupStyle.Cards or PopupStyle.Stacks => S(12), PopupStyle.Timeline => 0, _ => S(8) };
        if (b.Kind is BlockKind.WellItem) mx = S(14);
        return ToScreen(mx, b.Y, ClientSize.Width - mx * 2, b.H);
    }

    private Rectangle RemoveRect(Block b)
    {
        var r = BlockRect(b);
        int s = S(24);
        return Style == PopupStyle.Minimal && b.Kind == BlockKind.Item
            ? new Rectangle(r.Right - S(8) - s, r.Y + (r.Height - s) / 2, s, s)
            : new Rectangle(r.Right - S(10) - s, r.Y + S(8), s, s);
    }

    private Rectangle ThumbRect()
    {
        var cr = ContentRect;
        if (_total <= cr.Height || cr.Height <= 0) return Rectangle.Empty;
        int th = Math.Max(S(32), (int)((long)cr.Height * cr.Height / _total));
        int maxScroll = _total - cr.Height;
        int ty = cr.Y + (int)((cr.Height - th) * (_scroll / (double)maxScroll));
        int w = _hover == Hit.Thumb || _thumbDragging ? S(6) : S(4);
        return new Rectangle(cr.Right - S(4) - w, ty, w, th);
    }

    private IEnumerable<NotificationItem> VisibleItems =>
        _store.Items.Where(i => !(_unreadOnly && Style == PopupStyle.Cards) || !i.IsRead);

    /// <summary>Uygulamaya göre gruplar (en yeni bildirimi olan önce).</summary>
    private List<(string Key, List<NotificationItem> Items)> AppGroups() =>
        _store.Items.GroupBy(i => i.AppName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.ToList())).ToList();

    private void Rebuild()
    {
        _blocks.Clear();
        _tiles.Clear();
        _wellTop = _wellBottom = 0;
        int y = 0;

        switch (Style)
        {
            case PopupStyle.Minimal:
            {
                y = S(2);
                string? last = null;
                foreach (var item in VisibleItems)
                {
                    var grp = GroupOf(item.ArrivedAt);
                    if (grp != last)
                    {
                        if (!(last == null && grp == "BUGÜN"))
                        {
                            _blocks.Add(new Block { Kind = BlockKind.Day, Label = grp, Y = y, H = S(30) });
                            y += S(30);
                        }
                        last = grp;
                    }
                    _blocks.Add(new Block { Kind = BlockKind.Item, Item = item, Y = y, H = S(46) });
                    y += S(48);
                }
                y += S(10);
                break;
            }
            case PopupStyle.Cards:
            {
                y = S(4);
                foreach (var item in VisibleItems)
                {
                    _blocks.Add(new Block { Kind = BlockKind.Item, Item = item, Y = y, H = S(64) });
                    y += S(72);
                }
                y += S(84);
                break;
            }
            case PopupStyle.Stacks:
            {
                y = S(4);
                foreach (var (key, items) in AppGroups())
                {
                    bool open = _expanded.Contains(key);
                    int shown = open ? Math.Min(items.Count, 8) : 1;
                    bool layers = !open && items.Count > 1;
                    int h = S(10) + S(22) + S(6) + shown * S(40) + (shown - 1) * S(9) + S(10) + (layers ? S(12) : 0);
                    _blocks.Add(new Block { Kind = BlockKind.Group, Label = key, Items = items, Expanded = open, Y = y, H = h });
                    y += h + S(12);
                }
                y += S(6);
                break;
            }
            case PopupStyle.Timeline:
            {
                y = S(8);
                string? last = null;
                foreach (var item in VisibleItems)
                {
                    var grp = GroupOf(item.ArrivedAt);
                    if (grp != last)
                    {
                        if (!(last == null && grp == "BUGÜN"))
                        {
                            _blocks.Add(new Block { Kind = BlockKind.Day, Label = grp, Y = y, H = S(36) });
                            y += S(36);
                        }
                        last = grp;
                    }
                    _blocks.Add(new Block { Kind = BlockKind.Item, Item = item, Y = y, H = S(56) });
                    y += S(56);
                }
                y += S(8);
                break;
            }
            case PopupStyle.Grid:
            {
                var groups = AppGroups();
                if (_gridSel == null || !groups.Any(g => g.Key == _gridSel))
                    _gridSel = groups.FirstOrDefault(g => g.Items.Any(i => !i.IsRead)).Key ?? groups.FirstOrDefault().Key;

                int pad = S(10), gap = S(4);
                int cellW = (ClientSize.Width - pad * 2 - gap * 3) / 4, cellH = S(92);
                y = S(6);
                for (int i = 0; i < groups.Count; i++)
                {
                    int col = i % 4, row = i / 4;
                    var rect = new Rectangle(pad + col * (cellW + gap), y + row * (cellH + gap), cellW, cellH);
                    _tiles.Add(new Tile { Key = groups[i].Key, Latest = groups[i].Items[0], Count = groups[i].Items.Count,
                        Unread = groups[i].Items.Count(x => !x.IsRead), Rect = rect });
                }
                int rows = (groups.Count + 3) / 4;
                y += rows * cellH + Math.Max(0, rows - 1) * gap + S(10);

                var sel = groups.FirstOrDefault(g => g.Key == _gridSel).Items;
                if (sel != null && sel.Count > 0)
                {
                    _wellTop = y;
                    y += S(6);
                    foreach (var item in sel)
                    {
                        _blocks.Add(new Block { Kind = BlockKind.WellItem, Item = item, Y = y, H = S(58) });
                        y += S(58);
                    }
                    y += S(6);
                    _wellBottom = y;
                }
                y += S(10);
                break;
            }
        }

        _total = y;
        ClampScroll();
    }

    private void ClampScroll()
    {
        int max = Math.Max(0, _total - ContentRect.Height);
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
        if (t.Date == DateTime.Today || t.Date > DateTime.Today.AddDays(-7)) return t.ToString("HH:mm");
        return t.ToString("dd.MM.yy");
    }

    private static string Initials(string name)
    {
        var parts = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Length > 0 && char.IsLetterOrDigit(p[0])).ToList();
        if (parts.Count == 0) return "?";
        if (parts.Count == 1)
        {
            var caps = parts[0].Where(char.IsUpper).Take(2).ToArray();
            return caps.Length == 2 ? new string(caps) : char.ToUpper(parts[0][0]).ToString();
        }
        return $"{char.ToUpper(parts[0][0])}{char.ToUpper(parts[1][0])}";
    }

    private static string OneLine(string s) =>
        string.Join("  ·  ", s.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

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
    private const TextFormatFlags TFC = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;

    private void PaintAll(Graphics g)
    {
        var p = Theme.Current;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var bg = new SolidBrush(BackFor(p))) g.FillRectangle(bg, ClientRectangle);

        PaintHeader(g, p);

        if (!Collapsed)
        {
            var cr = ContentRect;
            var clip = g.Clip;
            g.SetClip(cr);
            if (_store.Items.Count == 0 || (_blocks.Count == 0 && _tiles.Count == 0)) PaintEmpty(g, p, cr);
            else
            {
                switch (Style)
                {
                    case PopupStyle.Minimal: PaintMinimal(g, p); break;
                    case PopupStyle.Cards: PaintCards(g, p); break;
                    case PopupStyle.Stacks: PaintStacks(g, p); break;
                    case PopupStyle.Timeline: PaintTimeline(g, p); break;
                    case PopupStyle.Grid: PaintGrid(g, p); break;
                }
                PaintThumb(g, p);
            }
            g.Clip = clip;

            if (Style == PopupStyle.Cards) PaintBar(g, p);
            PaintUndo(g, p);
            PaintGrip(g, p);
        }

        if (!IsWin11)
        {
            using var border = new Pen(p.Line);
            g.SmoothingMode = SmoothingMode.None;
            g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }
    }

    // ---------- Başlık ----------

    private void PaintHeader(Graphics g, Palette p)
    {
        var hr = HeaderRect;
        if (_flashOn)
        {
            using var fb = new SolidBrush(Theme.Mix(BackFor(p), p.Accent, 0.22));
            g.FillRectangle(fb, hr);
        }

        int unread = UnreadCount;
        int x = S(16);
        int right = Math.Min(ButtonsLeft, SegRects().Box.IsEmpty ? int.MaxValue : SegRects().Box.X) - S(8);

        if (Collapsed)
        {
            x = DrawBellCircle(g, p, x) + S(10);
            string head = unread > 0 ? $"{unread} yeni" : "Hepsi okundu";
            int hw = TextRenderer.MeasureText(head, _fHead, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, head, _fHead, new Rectangle(x, 0, Math.Min(hw + 2, right - x), HeaderH), p.Text, TF | TextFormatFlags.VerticalCenter);
            var latest = _store.Items.FirstOrDefault(i => !i.IsRead);
            if (latest != null && x + hw + S(12) < right)
                TextRenderer.DrawText(g, $"{latest.AppName}: {latest.Title}", _fBody,
                    new Rectangle(x + hw + S(10), 0, right - x - hw - S(10), HeaderH), p.Muted, TF | TextFormatFlags.VerticalCenter);
            if (unread > 0)
            {
                using var ab = new SolidBrush(p.Accent);
                g.FillRectangle(ab, 0, hr.Bottom - S(2), hr.Width, S(2));
            }
        }
        else
        {
            switch (Style)
            {
                case PopupStyle.Minimal:
                {
                    const string t = "Bildirimler";
                    int tw = TextRenderer.MeasureText(t, _fHead, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, t, _fHead, new Rectangle(x, 0, tw + 2, HeaderH), p.Text, TF | TextFormatFlags.VerticalCenter);
                    if (unread > 0) DrawCountPill(g, p, x + tw + S(8), HeaderH / 2, unread, p.Accent, p.AccentText);
                    break;
                }
                case PopupStyle.Cards:
                {
                    if (unread > 0)
                    {
                        string n = unread.ToString();
                        int nw = TextRenderer.MeasureText(n, _fHeadBig, Size.Empty, TextFormatFlags.NoPadding).Width;
                        TextRenderer.DrawText(g, n, _fHeadBig, new Rectangle(x, S(10), nw + 2, S(36)), p.Accent, TF | TextFormatFlags.VerticalCenter);
                        TextRenderer.DrawText(g, "yeni bildirim", _fBody, new Rectangle(x + nw + S(6), S(10), right - x - nw - S(6), S(38)),
                            p.Muted, TF | TextFormatFlags.VerticalCenter);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, "Hepsi okundu", _fHead, new Rectangle(x, 0, right - x, HeaderH), p.Muted, TF | TextFormatFlags.VerticalCenter);
                    }
                    PaintSeg(g, p);
                    break;
                }
                case PopupStyle.Timeline:
                {
                    const string t = "Bugün";
                    int tw = TextRenderer.MeasureText(t, _fHeadDay, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, t, _fHeadDay, new Rectangle(x, 0, tw + 2, HeaderH), p.Text, TF | TextFormatFlags.VerticalCenter);
                    if (unread > 0)
                        TextRenderer.DrawText(g, $"{unread} yeni", _fSmallBold, new Rectangle(x + tw + S(8), S(2), right - x - tw, HeaderH),
                            p.Accent, TF | TextFormatFlags.VerticalCenter);
                    break;
                }
                default: // Yığınlar, Izgara
                {
                    x = DrawBellCircle(g, p, x) + S(10);
                    string head = unread > 0 ? $"{unread} yeni" : "Hepsi okundu";
                    TextRenderer.DrawText(g, head, _fHead, new Rectangle(x, 0, right - x, HeaderH), unread > 0 ? p.Text : p.Muted,
                        TF | TextFormatFlags.VerticalCenter);
                    break;
                }
            }
        }

        foreach (var b in HeaderButtons())
        {
            bool hover = _hover == b.Hit;
            bool active = b.Hit == Hit.Pin && Pinned;
            bool disabled = (b.Hit == Hit.ReadAll && unread == 0) || (b.Hit == Hit.Clear && _store.Items.Count == 0);
            if ((hover && !disabled) || active)
            {
                using var path = Glyphs.RoundedRect(new RectangleF(b.R.X + S(2), b.R.Y + S(2), b.R.Width - S(4), b.R.Height - S(4)), S(7));
                using var hb = new SolidBrush(active ? p.AccentSoft : b.Hit == Hit.Clear || b.Hit == Hit.Close ? Theme.Mix(BackFor(p), p.Badge, 0.14) : p.Hover);
                g.FillPath(hb, path);
            }
            Color fc = disabled ? Theme.Mix(p.Muted, BackFor(p), 0.45)
                : active ? p.Accent
                : b.Hit == Hit.ReadAll ? p.Accent
                : (b.Hit is Hit.Clear or Hit.Close) && hover ? p.Badge
                : hover ? p.Text : p.Muted;
            TextRenderer.DrawText(g, b.Glyph, _glyphFont, b.R, fc, TFC);
        }
    }

    private int DrawBellCircle(Graphics g, Palette p, int x)
    {
        int d = S(30);
        var c = new Rectangle(x, (HeaderH - d) / 2, d, d);
        using (var ab = new SolidBrush(p.Accent)) g.FillEllipse(ab, c);
        var box = new RectangleF(c.X + d * 0.21f, c.Y + d * 0.2f, d * 0.58f, d * 0.58f);
        using var bell = Glyphs.Bell(box);
        using var clap = Glyphs.Clapper(box);
        using var wb = new SolidBrush(p.AccentText);
        g.FillPath(wb, bell);
        g.FillPath(wb, clap);
        return c.Right;
    }

    private void DrawCountPill(Graphics g, Palette p, int x, int cy, int n, Color bg, Color fg)
    {
        string t = n > 99 ? "99+" : n.ToString();
        int h = S(20);
        int w = Math.Max(h, TextRenderer.MeasureText(t, _fSmallBold, Size.Empty, TextFormatFlags.NoPadding).Width + S(12));
        var r = new Rectangle(x, cy - h / 2, w, h);
        using (var path = Glyphs.Pill(r))
        using (var b = new SolidBrush(bg))
            g.FillPath(b, path);
        TextRenderer.DrawText(g, t, _fSmallBold, r, fg, TFC);
    }

    private void PaintSeg(Graphics g, Palette p)
    {
        var (all, nw, box) = SegRects();
        if (box.IsEmpty) return;
        using (var path = Glyphs.RoundedRect(box, S(9)))
        using (var b = new SolidBrush(p.Panel))
            g.FillPath(b, path);
        foreach (var (r, text, on, hit) in new[] { (all, "Tümü", !_unreadOnly, Hit.SegAll), (nw, "Yeni", _unreadOnly, Hit.SegNew) })
        {
            if (on)
            {
                using var path = Glyphs.RoundedRect(r, S(7));
                using var b = new SolidBrush(p.IsDark ? Theme.Hex("#2d353f") : Theme.Hex("#e8ebef"));
                g.FillPath(b, path);
            }
            TextRenderer.DrawText(g, text, _fSeg, r, on || _hover == hit ? p.Text : p.Muted, TFC);
        }
    }

    // ---------- Ortak parçalar ----------

    private void DrawAvatar(Graphics g, NotificationItem item, Rectangle r, float radius, bool circle)
    {
        using var b = new SolidBrush(Theme.AvatarColorFor(item));
        if (circle) g.FillEllipse(b, r);
        else
        {
            using var path = Glyphs.RoundedRect(r, radius);
            g.FillPath(b, path);
        }
        TextRenderer.DrawText(g, Initials(item.AppName), AvatarFont(r.Height), r, Color.White, TFC);
    }

    private Font AvatarFont(int px)
    {
        int size = Math.Max(7, (int)Math.Round(px * 0.36));
        if (!_avatarFonts.TryGetValue(size, out var f))
        {
            f = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
            _avatarFonts[size] = f;
        }
        return f;
    }

    private Color TitleColor(Palette p, NotificationItem i) => i.IsRead ? Theme.Mix(p.Text, p.Muted, 0.4) : p.Text;
    private Font TitleFont(NotificationItem i) => i.IsRead ? _fTitleRead : _fTitle;

    private bool IsHoverBlock(int idx) => idx == _hoverIdx && _hover is Hit.Item or Hit.ItemRemove or Hit.Group or Hit.GroupRemove;

    private void DrawRemoveButton(Graphics g, Palette p, Rectangle rr, Color bg)
    {
        bool rh = _hover is Hit.ItemRemove or Hit.GroupRemove;
        using (var path = Glyphs.RoundedRect(rr, S(6)))
        using (var hb = new SolidBrush(rh ? Theme.Mix(bg, p.Badge, 0.2) : Theme.Mix(bg, p.Text, 0.08)))
            g.FillPath(hb, path);
        TextRenderer.DrawText(g, GClose, _glyphSmallFont, rr, rh ? p.Badge : p.Muted, TFC);
    }

    /// <summary>Sağ üstte zaman ya da (üzerindeyken) kaldır düğmesi. Kullanılan genişliği döndürür.</summary>
    private int DrawTimeOrRemove(Graphics g, Palette p, Block b, int idx, Rectangle timeArea, Color bg, bool accentTime)
    {
        if (IsHoverBlock(idx))
        {
            var rr = RemoveRect(b);
            DrawRemoveButton(g, p, rr, bg);
            return rr.Width + S(6);
        }
        var item = b.Item ?? b.Items![0];
        string time = FormatTime(item.ArrivedAt);
        int tw = TextRenderer.MeasureText(g, time, _fSmall, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, time, _fSmall, new Rectangle(timeArea.Right - tw, timeArea.Y, tw + 1, timeArea.Height),
            accentTime ? p.Accent : p.Muted, TF | TextFormatFlags.VerticalCenter);
        return tw + S(8);
    }

    // ---------- 1. Minimal liste ----------

    private void PaintMinimal(Graphics g, Palette p)
    {
        Color raised = Theme.Mix(p.Panel, p.Text, p.IsDark ? 0.05 : 0.035);
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            var r = BlockRect(b);
            if (r.Bottom < ContentRect.Top || r.Top > ContentRect.Bottom) continue;

            if (b.Kind == BlockKind.Day)
            {
                int lw = TextRenderer.MeasureText(b.Label, _fCaps, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, b.Label, _fCaps, new Rectangle(r.X + S(8), r.Y + S(10), lw + 2, S(16)), p.Muted, TF);
                using var pen = new Pen(p.Line);
                g.DrawLine(pen, r.X + S(8) + lw + S(10), r.Y + S(18), r.Right - S(8), r.Y + S(18));
                continue;
            }

            var item = b.Item!;
            bool hover = IsHoverBlock(i);
            Color bg = hover ? Theme.Mix(item.IsRead ? p.Panel : raised, p.Text, 0.05) : item.IsRead ? p.Panel : raised;
            if (bg != p.Panel)
            {
                using var path = Glyphs.RoundedRect(r, S(10));
                using var bb = new SolidBrush(bg);
                g.FillPath(bb, path);
            }
            int cy = r.Y + r.Height / 2;
            if (!item.IsRead)
            {
                using var db = new SolidBrush(p.Accent);
                g.FillEllipse(db, r.X + S(8), cy - S(3), S(6), S(6));
            }
            var av = new Rectangle(r.X + S(22), cy - S(14), S(28), S(28));
            DrawAvatar(g, item, av, 0, circle: true);

            int used = DrawTimeOrRemove(g, p, b, i, new Rectangle(r.X, r.Y, r.Width - S(10), r.Height), bg, !item.IsRead);
            int tx = av.Right + S(10), tr = r.Right - S(10) - used;
            var tf = TitleFont(item);
            int titleW = Math.Min(TextRenderer.MeasureText(g, item.Title, tf, Size.Empty, TextFormatFlags.NoPadding).Width + 2,
                (int)((tr - tx) * 0.62));
            TextRenderer.DrawText(g, item.Title, tf, new Rectangle(tx, r.Y, titleW, r.Height), TitleColor(p, item), TF | TextFormatFlags.VerticalCenter);
            if (item.Body.Length > 0 && tr - tx - titleW > S(30))
                TextRenderer.DrawText(g, OneLine(item.Body), _fBody, new Rectangle(tx + titleW + S(6), r.Y, tr - tx - titleW - S(6), r.Height),
                    p.Muted, TF | TextFormatFlags.VerticalCenter);
        }
    }

    // ---------- 2. Kartlar ----------

    private void PaintCards(Graphics g, Palette p)
    {
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            var r = BlockRect(b);
            if (r.Bottom < ContentRect.Top || r.Top > ContentRect.Bottom) continue;
            var item = b.Item!;
            bool hover = IsHoverBlock(i);
            Color bg = hover ? Theme.Mix(p.Panel, p.Text, 0.04) : p.Panel;
            using (var path = Glyphs.RoundedRect(r, S(14)))
            using (var bb = new SolidBrush(bg))
                g.FillPath(bb, path);

            var av = new Rectangle(r.X + S(12), r.Y + (r.Height - S(38)) / 2, S(38), S(38));
            DrawAvatar(g, item, av, S(11), circle: false);
            if (!item.IsRead)
            {
                var dot = new Rectangle(av.Right - S(9), av.Y - S(3), S(12), S(12));
                using (var ring = new SolidBrush(bg)) g.FillEllipse(ring, Rectangle.Inflate(dot, S(2), S(2)));
                using var ab = new SolidBrush(p.Accent);
                g.FillEllipse(ab, dot);
            }

            int tx = av.Right + S(12);
            var top = new Rectangle(tx, r.Y + S(11), r.Right - S(14) - tx, S(22));
            int used = DrawTimeOrRemove(g, p, b, i, top, bg, !item.IsRead);
            TextRenderer.DrawText(g, item.Title, TitleFont(item), new Rectangle(tx, top.Y, top.Width - used, top.Height), TitleColor(p, item),
                TF | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, OneLine(item.Body), _fBody, new Rectangle(tx, top.Bottom + S(1), r.Right - S(14) - tx, S(20)), p.Muted,
                TF | TextFormatFlags.VerticalCenter);
        }

        // Alttaki eylem çubuğunun arkasında içerik kaybolsun: üstte yumuşak geçiş, çubuk hizasından aşağısı düz zemin
        var bar = BarRects().Bar;
        if (bar.IsEmpty) return;
        int fadeH = S(44);
        var fade = new Rectangle(0, bar.Y - fadeH, ClientSize.Width, fadeH);
        using (var lg = new LinearGradientBrush(new Rectangle(fade.X, fade.Y - 1, fade.Width, fade.Height + 2),
                   Color.FromArgb(0, p.Bg), p.Bg, LinearGradientMode.Vertical))
            g.FillRectangle(lg, fade);
        using (var solid = new SolidBrush(p.Bg))
            g.FillRectangle(solid, 0, bar.Y, ClientSize.Width, ClientSize.Height - bar.Y);
    }

    private void PaintBar(Graphics g, Palette p)
    {
        var (bar, read, clear, set) = BarRects();
        if (bar.IsEmpty) return;
        Color barBg = p.IsDark ? Theme.Hex("#2a323d") : Theme.Hex("#1d2430");
        Color iconC = Theme.Hex("#c3cad4");
        using (var sh = Glyphs.RoundedRect(new RectangleF(bar.X, bar.Y + S(4), bar.Width, bar.Height), S(16)))
        using (var sb = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            g.FillPath(sb, sh);
        using (var path = Glyphs.RoundedRect(bar, S(16)))
        using (var b = new SolidBrush(barBg))
            g.FillPath(b, path);

        bool enabled = UnreadCount > 0;
        if (enabled)
        {
            using var path = Glyphs.RoundedRect(read, S(11));
            using var b = new SolidBrush(_hover == Hit.ReadAll ? Theme.Mix(p.Accent, Color.White, 0.12) : p.Accent);
            g.FillPath(b, path);
        }
        Color rc = enabled ? p.AccentText : Theme.Mix(iconC, barBg, 0.45);
        TextRenderer.DrawText(g, GCheckAll, _glyphFont, new Rectangle(read.X + S(12), read.Y, S(20), read.Height), rc, TFC);
        TextRenderer.DrawText(g, "Tümünü oku", _fSeg, new Rectangle(read.X + S(12 + 20 + 6), read.Y, read.Width - S(12 + 20 + 6), read.Height), rc,
            TF | TextFormatFlags.VerticalCenter);

        foreach (var (r, glyph, hit) in new[] { (clear, GDelete, Hit.Clear), (set, GSettings, Hit.Settings) })
        {
            if (_hover == hit)
            {
                using var path = Glyphs.RoundedRect(r, S(11));
                using var b = new SolidBrush(Theme.Mix(barBg, Color.White, 0.1));
                g.FillPath(b, path);
            }
            bool dis = hit == Hit.Clear && _store.Items.Count == 0;
            TextRenderer.DrawText(g, glyph, _glyphFont, r, dis ? Theme.Mix(iconC, barBg, 0.45) : hit == Hit.Clear && _hover == hit ? p.Badge : iconC, TFC);
        }
    }

    // ---------- 3. Uygulama yığınları ----------

    private void PaintStacks(Graphics g, Palette p)
    {
        Color card = p.IsDark ? Theme.Hex("#232a33") : p.Panel;
        Color layer1 = p.IsDark ? Theme.Hex("#2a313b") : Theme.Hex("#f8f9fb");
        Color layer2 = p.IsDark ? Theme.Hex("#20262e") : Theme.Hex("#e3e6eb");

        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            var r = BlockRect(b);
            if (r.Bottom < ContentRect.Top || r.Top > ContentRect.Bottom) continue;
            var items = b.Items!;
            bool layers = !b.Expanded && items.Count > 1;
            var cardR = layers ? new Rectangle(r.X, r.Y, r.Width, r.Height - S(12)) : r;
            if (layers)
            {
                using (var l2 = Glyphs.RoundedRect(new Rectangle(r.X + S(14), r.Bottom - S(20), r.Width - S(28), S(20)), S(12)))
                using (var b2 = new SolidBrush(layer2))
                    g.FillPath(b2, l2);
                using (var l1 = Glyphs.RoundedRect(new Rectangle(r.X + S(7), r.Bottom - S(25), r.Width - S(14), S(20)), S(12)))
                using (var b1 = new SolidBrush(layer1))
                    g.FillPath(b1, l1);
            }
            bool hover = IsHoverBlock(i);
            Color bg = hover ? Theme.Mix(card, p.Text, 0.04) : card;
            using (var path = Glyphs.RoundedRect(cardR, S(14)))
            using (var cb = new SolidBrush(bg))
                g.FillPath(cb, path);
            if (!p.IsDark)
            {
                using var path = Glyphs.RoundedRect(cardR, S(14));
                using var pen = new Pen(p.Line);
                g.DrawPath(pen, path);
            }

            // Uygulama satırı
            int x = cardR.X + S(14), y = cardR.Y + S(10);
            var tile = new Rectangle(x, y, S(22), S(22));
            DrawAvatar(g, items[0], tile, S(7), circle: false);
            int unread = items.Count(it => !it.IsRead);
            var head = new Rectangle(tile.Right + S(8), y, cardR.Right - S(14) - tile.Right - S(8), S(22));
            int used = DrawTimeOrRemove(g, p, b, i, head, bg, unread > 0);
            int nameW = Math.Min(TextRenderer.MeasureText(b.Label, _fSmallBold, Size.Empty, TextFormatFlags.NoPadding).Width + 2,
                head.Width - used - S(36));
            TextRenderer.DrawText(g, b.Label, _fSmallBold, new Rectangle(head.X, head.Y, nameW, head.Height), p.Muted, TF | TextFormatFlags.VerticalCenter);
            if (unread > 0) DrawCountPill(g, p, head.X + nameW + S(6), head.Y + head.Height / 2, unread, p.Accent, p.AccentText);
            if (items.Count > 1 && !b.Expanded)
            {
                string more = $"+{items.Count - 1}";
                int mw = TextRenderer.MeasureText(more, _fSmall, Size.Empty, TextFormatFlags.NoPadding).Width;
                int mx = head.Right - used - mw - S(4);
                if (mx > head.X + nameW + S(40))
                    TextRenderer.DrawText(g, more, _fSmall, new Rectangle(mx, head.Y, mw + 2, head.Height), p.Muted, TF | TextFormatFlags.VerticalCenter);
            }

            // Bildirimler
            y = head.Bottom + S(6);
            int shown = b.Expanded ? Math.Min(items.Count, 8) : 1;
            for (int k = 0; k < shown; k++)
            {
                var it = items[k];
                if (k > 0)
                {
                    using var pen = new Pen(p.IsDark ? Theme.Hex("#323b46") : Theme.Hex("#e6e9ed"));
                    g.DrawLine(pen, cardR.X + S(14), y + S(4), cardR.Right - S(14), y + S(4));
                    y += S(9);
                }
                int w = cardR.Right - S(14) - x;
                TextRenderer.DrawText(g, it.Title, TitleFont(it), new Rectangle(x, y, w, S(21)), TitleColor(p, it), TF | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, OneLine(it.Body), _fBody, new Rectangle(x, y + S(20), w, S(19)), p.Muted, TF | TextFormatFlags.VerticalCenter);
                y += S(40);
            }
        }
    }

    // ---------- 4. Zaman çizelgesi ----------

    private void PaintTimeline(Graphics g, Palette p)
    {
        int lineX = S(75);
        var cr = ContentRect;
        using (var lb = new SolidBrush(p.Line))
            g.FillRectangle(lb, lineX - S(1), cr.Y, S(2), cr.Height);

        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            var r = BlockRect(b);
            if (r.Bottom < cr.Top || r.Top > cr.Bottom) continue;

            if (b.Kind == BlockKind.Day)
            {
                int lw = TextRenderer.MeasureText(b.Label, _fCaps, Size.Empty, TextFormatFlags.NoPadding).Width + S(20);
                var chip = new Rectangle(lineX - lw / 2, r.Y + S(6), lw, S(20));
                using (var path = Glyphs.Pill(chip))
                using (var cb = new SolidBrush(p.IsDark ? Theme.Hex("#2a313b") : Theme.Hex("#eef0f3")))
                    g.FillPath(cb, path);
                TextRenderer.DrawText(g, b.Label, _fCaps, chip, p.Muted, TFC);
                continue;
            }

            var item = b.Item!;
            bool hover = IsHoverBlock(i);
            if (hover)
            {
                using var path = Glyphs.RoundedRect(new Rectangle(lineX + S(22), r.Y - S(2), r.Right - lineX - S(30), S(48)), S(10));
                using var hb = new SolidBrush(p.Hover);
                g.FillPath(hb, path);
            }

            string time = FormatTime(item.ArrivedAt);
            TextRenderer.DrawText(g, time, item.IsRead ? _fSmall : _fSmallBold, new Rectangle(0, r.Y, S(54), S(28)),
                item.IsRead ? p.Muted : p.Accent, TF | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

            var av = new Rectangle(lineX - S(14), r.Y, S(28), S(28));
            if (!item.IsRead)
            {
                using var ring = new SolidBrush(p.Accent);
                g.FillEllipse(ring, Rectangle.Inflate(av, S(5), S(5)));
            }
            using (var gap = new SolidBrush(p.Panel)) g.FillEllipse(gap, Rectangle.Inflate(av, S(3), S(3)));
            DrawAvatar(g, item, av, 0, circle: true);

            int tx = lineX + S(30);
            int tr = r.Right - S(16);
            if (hover)
            {
                var rr = RemoveRect(b);
                DrawRemoveButton(g, p, rr, p.Hover);
                tr = rr.X - S(6);
            }
            TextRenderer.DrawText(g, item.Title, TitleFont(item), new Rectangle(tx, r.Y + S(1), tr - tx, S(21)), TitleColor(p, item),
                TF | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, OneLine(item.Body), _fBody, new Rectangle(tx, r.Y + S(22), tr - tx, S(19)), p.Muted,
                TF | TextFormatFlags.VerticalCenter);
        }
    }

    // ---------- 5. Simge ızgarası ----------

    private void PaintGrid(Graphics g, Palette p)
    {
        Color selBg = p.IsDark ? Theme.Hex("#2a313b") : Theme.Hex("#eef0f3");
        Color well = p.IsDark ? Theme.Hex("#171c22") : Theme.Hex("#f4f5f7");

        for (int i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            var r = ToScreen(t.Rect.X, t.Rect.Y, t.Rect.Width, t.Rect.Height);
            if (r.Bottom < ContentRect.Top || r.Top > ContentRect.Bottom) continue;
            bool on = t.Key == _gridSel;
            bool hover = _hover == Hit.Tile && _hoverIdx == i;
            if (on || hover)
            {
                using var path = Glyphs.RoundedRect(r, S(14));
                using var b = new SolidBrush(on ? selBg : p.Hover);
                g.FillPath(b, path);
            }
            var av = new Rectangle(r.X + (r.Width - S(50)) / 2, r.Y + S(10), S(50), S(50));
            if (on)
            {
                using var ring = Glyphs.RoundedRect(Rectangle.Inflate(av, S(3), S(3)), S(17));
                using var rb = new SolidBrush(p.Accent);
                g.FillPath(rb, ring);
                using var gap = Glyphs.RoundedRect(Rectangle.Inflate(av, S(1), S(1)), S(15));
                using var gb = new SolidBrush(selBg);
                g.FillPath(gb, gap);
            }
            DrawAvatar(g, t.Latest, av, S(15), circle: false);
            if (t.Unread > 0)
            {
                string n = t.Unread > 99 ? "99+" : t.Unread.ToString();
                int h = S(20);
                int w = Math.Max(h, TextRenderer.MeasureText(n, _fSmallBold, Size.Empty, TextFormatFlags.NoPadding).Width + S(10));
                var br = new Rectangle(av.Right - w + S(6), av.Y - S(6), w, h);
                using (var ring = Glyphs.Pill(Rectangle.Inflate(br, S(2), S(2))))
                using (var rb = new SolidBrush(on ? selBg : hover ? p.Hover : p.Panel))
                    g.FillPath(rb, ring);
                using (var pill = Glyphs.Pill(br))
                using (var bb = new SolidBrush(p.Badge))
                    g.FillPath(bb, pill);
                TextRenderer.DrawText(g, n, _fSmallBold, br, Color.White, TFC);
            }
            TextRenderer.DrawText(g, ShortName(t.Key), _fSmall, new Rectangle(r.X + S(4), av.Bottom + S(6), r.Width - S(8), S(16)),
                on ? p.Text : p.Muted, TF | TextFormatFlags.HorizontalCenter);
        }

        if (_wellBottom > _wellTop)
        {
            var wr = ToScreen(S(10), _wellTop, ClientSize.Width - S(20), _wellBottom - _wellTop);
            using (var path = Glyphs.RoundedRect(wr, S(14)))
            using (var wb = new SolidBrush(well))
                g.FillPath(wb, path);
        }

        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            var r = BlockRect(b);
            if (r.Bottom < ContentRect.Top || r.Top > ContentRect.Bottom) continue;
            var item = b.Item!;
            bool hover = IsHoverBlock(i);
            if (hover)
            {
                using var path = Glyphs.RoundedRect(new Rectangle(r.X - S(2), r.Y + S(2), r.Width + S(4), r.Height - S(4)), S(10));
                using var hb = new SolidBrush(Theme.Mix(well, p.Text, 0.05));
                g.FillPath(hb, path);
            }
            if (i > 0 && !hover && !IsHoverBlock(i - 1))
            {
                using var pen = new Pen(p.Line);
                g.DrawLine(pen, r.X + S(4), r.Y, r.Right - S(4), r.Y);
            }
            if (!item.IsRead)
            {
                using var db = new SolidBrush(p.Accent);
                g.FillEllipse(db, r.X + S(2), r.Y + S(17), S(7), S(7));
            }
            int tx = r.X + S(16);
            var top = new Rectangle(tx, r.Y + S(9), r.Right - S(6) - tx, S(21));
            int used = DrawTimeOrRemove(g, p, b, i, top, hover ? Theme.Mix(well, p.Text, 0.05) : well, false);
            TextRenderer.DrawText(g, item.Title, TitleFont(item), new Rectangle(tx, top.Y, top.Width - used, top.Height), TitleColor(p, item),
                TF | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, OneLine(item.Body), _fBody, new Rectangle(tx, top.Bottom, r.Right - S(6) - tx, S(19)), p.Muted,
                TF | TextFormatFlags.VerticalCenter);
        }
    }

    private static string ShortName(string app)
    {
        var parts = app.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts[0] is "Microsoft" or "Google" or "Windows") return string.Join(' ', parts.Skip(1));
        return app;
    }

    // ---------- Boş durum, geri al, tutamak, kaydırma çubuğu ----------

    private void PaintEmpty(Graphics g, Palette p, Rectangle cr)
    {
        if (Style == PopupStyle.Cards) cr = new Rectangle(cr.X, cr.Y, cr.Width, cr.Height - S(70));
        int size = S(56);
        int blockH = size + S(16) + S(22) + S(20);
        int top = cr.Y + Math.Max(S(10), (cr.Height - blockH) / 2);
        var circle = new Rectangle(cr.X + (cr.Width - size) / 2, top, size, size);
        using (var cb = new SolidBrush(p.IsDark ? Theme.Mix(BackFor(p), p.Text, 0.07) : Theme.Mix(BackFor(p), p.Text, 0.05))) g.FillEllipse(cb, circle);
        var box = RectangleF.Inflate(circle, -size * 0.22f, -size * 0.22f);
        using (var bell = Glyphs.Bell(box))
        using (var clap = Glyphs.Clapper(box))
        using (var pen = new Pen(p.Muted, Math.Max(1.5f, S(2))) { LineJoin = LineJoin.Round })
        using (var mb = new SolidBrush(p.Muted))
        {
            g.DrawPath(pen, bell);
            g.FillPath(mb, clap);
        }
        bool filtered = _unreadOnly && Style == PopupStyle.Cards && _store.Items.Count > 0;
        string title = filtered ? "Okunmamış bildirim yok" : "Her şey sakin";
        int y = circle.Bottom + S(16);
        TextRenderer.DrawText(g, title, _fEmpty, new Rectangle(cr.X, y, cr.Width, S(22)), p.Text, TF | TextFormatFlags.HorizontalCenter);
    }

    private void PaintUndo(Graphics g, Palette p)
    {
        var r = UndoRect();
        if (r.IsEmpty) return;
        Color bg = p.IsDark ? Theme.Hex("#2f3843") : Theme.Hex("#1d2430");
        using (var sh = Glyphs.Pill(new RectangleF(r.X, r.Y + S(3), r.Width, r.Height)))
        using (var sb = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
            g.FillPath(sb, sh);
        using (var path = Glyphs.Pill(r))
        using (var b = new SolidBrush(_hover == Hit.Undo ? Theme.Mix(bg, Color.White, 0.08) : bg))
            g.FillPath(b, path);
        int tw = TextRenderer.MeasureText(_undoText, _fSmall, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, _undoText, _fSmall, new Rectangle(r.X + S(16), r.Y, tw + 2, r.Height), Theme.Hex("#e8ebf0"), TF | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, "Geri al", _fSmallBold, new Rectangle(r.X + S(16) + tw + S(14), r.Y, r.Right - S(16) - (r.X + S(16) + tw + S(14)) + 2, r.Height),
            Theme.AccentFor(_settings.Accent, true), TF | TextFormatFlags.VerticalCenter);
    }

    private void PaintGrip(Graphics g, Palette p)
    {
        var gr = GripRect;
        using var db = new SolidBrush(_hover == Hit.Grip || _resizing ? p.Text : Theme.Mix(p.Muted, BackFor(p), 0.45));
        float dot = Math.Max(2f, S(2f));
        float step = S(4f);
        for (int row = 0; row < 3; row++)
            for (int col = 0; col <= row; col++)
                g.FillEllipse(db, gr.Right - S(2) - col * step - dot, gr.Bottom - S(2) - (2 - row) * step - dot, dot, dot);
    }

    private void PaintThumb(Graphics g, Palette p)
    {
        var thumb = ThumbRect();
        if (thumb.IsEmpty) return;
        using var path = Glyphs.RoundedRect(thumb, thumb.Width / 2f);
        using var tb = new SolidBrush(Color.FromArgb(_hover == Hit.Thumb || _thumbDragging ? 170 : 90, p.Muted));
        g.FillPath(tb, path);
    }

    #endregion

    #region Fare

    private (Hit Hit, int Idx) HitTest(Point pt)
    {
        foreach (var b in HeaderButtons())
            if (b.R.Contains(pt)) return (b.Hit, -1);
        var (all, nw, _) = SegRects();
        if (all.Contains(pt)) return (Hit.SegAll, -1);
        if (nw.Contains(pt)) return (Hit.SegNew, -1);
        if (HeaderRect.Contains(pt)) return (Hit.Drag, -1);
        if (Collapsed) return (Hit.None, -1);

        var undo = UndoRect();
        if (!undo.IsEmpty && undo.Contains(pt)) return (Hit.Undo, -1);

        var (bar, read, clear, set) = BarRects();
        if (!bar.IsEmpty && bar.Contains(pt))
        {
            if (read.Contains(pt)) return (Hit.ReadAll, -1);
            if (clear.Contains(pt)) return (Hit.Clear, -1);
            if (set.Contains(pt)) return (Hit.Settings, -1);
            return (Hit.None, -1);
        }
        if (GripRect.Contains(pt)) return (Hit.Grip, -1);
        if (!ContentRect.Contains(pt)) return (Hit.None, -1);

        var thumb = ThumbRect();
        if (!thumb.IsEmpty && Rectangle.Inflate(thumb, S(4), 0).Contains(pt)) return (Hit.Thumb, -1);

        for (int i = 0; i < _tiles.Count; i++)
        {
            var t = _tiles[i];
            if (ToScreen(t.Rect.X, t.Rect.Y, t.Rect.Width, t.Rect.Height).Contains(pt)) return (Hit.Tile, i);
        }
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            if (b.Kind == BlockKind.Day) continue;
            var r = BlockRect(b);
            if (Style == PopupStyle.Timeline) r = new Rectangle(0, r.Y - S(4), ClientSize.Width, r.Height);
            if (!r.Contains(pt)) continue;
            bool remove = RemoveRect(b).Contains(pt);
            if (b.Kind == BlockKind.Group) return (remove ? Hit.GroupRemove : Hit.Group, i);
            return (remove ? Hit.ItemRemove : Hit.Item, i);
        }
        return (Hit.None, -1);
    }

    private NotificationItem? ItemAt(Hit hit, int idx) => hit switch
    {
        Hit.Item or Hit.ItemRemove when idx >= 0 && idx < _blocks.Count => _blocks[idx].Item,
        Hit.Group or Hit.GroupRemove when idx >= 0 && idx < _blocks.Count => _blocks[idx].Items![0],
        Hit.Tile when idx >= 0 && idx < _tiles.Count => _tiles[idx].Latest,
        _ => null
    };

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_thumbDragging)
        {
            var cr = ContentRect;
            var thumb = ThumbRect();
            int track = cr.Height - thumb.Height;
            if (track > 0)
            {
                int maxScroll = _total - cr.Height;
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

        var (hit, idx) = HitTest(e.Location);
        if (hit != _hover || idx != _hoverIdx)
        {
            _hover = hit;
            _hoverIdx = idx;
            bool disabled = (hit == Hit.ReadAll && UnreadCount == 0) || (hit == Hit.Clear && _store.Items.Count == 0);
            Cursor = hit switch
            {
                Hit.Grip => Cursors.SizeNWSE,
                Hit.Drag or Hit.None or Hit.Thumb => Cursors.Default,
                _ => disabled ? Cursors.Default : Cursors.Hand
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

        var item = ItemAt(_hover, _hoverIdx);
        switch (_hover)
        {
            case Hit.ItemRemove: tip = "Listeden kaldır"; break;
            case Hit.GroupRemove: tip = "Bu uygulamanın bildirimlerini sil"; break;
            case Hit.Item when item != null:
                tip = $"{item.AppName}  —  {item.ArrivedAt:dd.MM.yyyy HH:mm:ss}{Environment.NewLine}{item.FullText}" +
                      (item.OriginalAppName.Length > 0 && item.OriginalAppName != item.AppName || item.Site.Length > 0
                          ? $"{Environment.NewLine}{Environment.NewLine}Kaynak: {(item.OriginalAppName.Length > 0 ? item.OriginalAppName : item.AppName)}" +
                            (item.Site.Length > 0 ? $" · {item.Site}" : "")
                          : "");
                break;
            case Hit.Group when _hoverIdx >= 0:
                var grp = _blocks[_hoverIdx];
                tip = $"{grp.Label} · {grp.Items!.Count} bildirim{Environment.NewLine}" + (grp.Expanded ? "Daraltmak için tıklayın" : "Hepsini görmek için tıklayın");
                break;
            case Hit.Tile when _hoverIdx >= 0:
                tip = $"{_tiles[_hoverIdx].Key} · {_tiles[_hoverIdx].Count} bildirim";
                break;
            case Hit.Grip: tip = "Boyutlandır"; break;
            case Hit.Undo: tip = "Silinenleri geri getir"; break;
            case Hit.ReadAll when Style == PopupStyle.Cards && !Collapsed: tip = "Tümünü okundu say"; break;
            case Hit.Clear when Style == PopupStyle.Cards && !Collapsed: tip = "Tümünü sil (sağ tık: yalnızca okunmuşlar ya da eskiler)"; break;
            case Hit.Settings when Style == PopupStyle.Cards && !Collapsed: tip = "Ayarlar"; break;
        }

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
        _hoverIdx = -1;
        UpdateTooltip();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var (hit, idx) = HitTest(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            if (hit == Hit.Clear)
            {
                _clearMenu.Show(this, e.Location);
                Invalidate();
                return;
            }
            var item = ItemAt(hit, idx);
            if (item != null)
            {
                _menuItem = item;
                _itemMenu.Show(this, e.Location);
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (hit == Hit.Drag && e.Clicks == 2)
        {
            if (Pinned) SetCollapsed(!Collapsed);
            _down = Hit.None;
            return;
        }

        _down = hit;
        _downIdx = idx;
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

        var (hit, idx) = HitTest(e.Location);
        var down = _down;
        _down = Hit.None;
        if (hit != down || idx != _downIdx) return;

        switch (hit)
        {
            case Hit.Close: OnCloseClicked(); break;
            case Hit.Pin: Pinned = !Pinned; break;
            case Hit.Settings: SettingsRequested?.Invoke(this, EventArgs.Empty); break;
            case Hit.Collapse: SetCollapsed(!Collapsed); break;
            case Hit.ReadAll:
                if (UnreadCount == 0) break;
                _store.MarkAllRead();
                Acknowledged?.Invoke(this, EventArgs.Empty);
                break;
            case Hit.Clear:
                // Tek tıkla hepsini sil; birkaç saniye "Geri al" çıkar
                DeleteWithUndo(_ => true);
                break;
            case Hit.SegAll: _unreadOnly = false; _scroll = 0; Rebuild(); Invalidate(); break;
            case Hit.SegNew: _unreadOnly = true; _scroll = 0; Rebuild(); Invalidate(); break;
            case Hit.Undo: UndoDelete(); break;
            case Hit.Item:
                if (ItemAt(hit, idx) is { } it)
                {
                    if (_settings.ClickAction == ClickAction.OpenApp && OpenRequested != null)
                        OpenRequested.Invoke(this, it); // açar ve okundu sayar
                    else
                        _store.MarkRead(it);
                    Acknowledged?.Invoke(this, EventArgs.Empty);
                }
                break;
            case Hit.ItemRemove:
                if (ItemAt(hit, idx) is { } rm) _store.Remove(rm);
                break;
            case Hit.Group:
            {
                var grp = _blocks[idx];
                if (!_expanded.Add(grp.Label)) _expanded.Remove(grp.Label);
                foreach (var gi in grp.Items!.Where(x => !x.IsRead).ToList()) gi.IsRead = true;
                _store.NotifyChanged();
                Acknowledged?.Invoke(this, EventArgs.Empty);
                break;
            }
            case Hit.GroupRemove:
            {
                var key = _blocks[idx].Label;
                DeleteWithUndo(i => string.Equals(i.AppName, key, StringComparison.OrdinalIgnoreCase));
                break;
            }
            case Hit.Tile:
                _gridSel = _tiles[idx].Key;
                _scroll = 0;
                Rebuild();
                Invalidate();
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Collapsed) return;
        _scroll -= e.Delta / 120 * S(56);
        ClampScroll();
        var (hit, idx) = HitTest(PointToClient(Cursor.Position));
        _hover = hit; _hoverIdx = idx;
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
        var open = new ToolStripMenuItem("Uygulamayı aç", null, (_, _) => { if (_menuItem != null) OpenRequested?.Invoke(this, _menuItem); });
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

        _itemMenu.Items.AddRange(new ToolStripItem[] { open, read, copy, remove, new ToolStripSeparator(), rename, ignore });
        _itemMenu.Opening += (_, e) =>
        {
            if (_menuItem == null) { e.Cancel = true; return; }
            read.Enabled = !_menuItem.IsRead;
            ignore.Text = $"\"{_menuItem.AppName}\" uygulamasını yoksay";
            open.Text = _menuItem.Site.Length > 0 && _menuItem.AppName == _menuItem.OriginalAppName
                ? $"\"{_menuItem.Site}\" sitesini aç"
                : $"\"{_menuItem.AppName}\" uygulamasını aç";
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
        else { _hover = Hit.None; _hoverIdx = -1; }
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
            foreach (var f in new[] { _fTitle, _fTitleRead, _fBody, _fSmall, _fSmallBold, _fCaps, _fHead, _fHeadBig,
                         _fHeadDay, _fSeg, _fEmpty, _glyphFont, _glyphSmallFont })
                f.Dispose();
            foreach (var f in _avatarFonts.Values) f.Dispose();
        }
        base.Dispose(disposing);
    }

    #endregion
}

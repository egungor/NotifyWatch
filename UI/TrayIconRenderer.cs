using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace NotifyWatch.UI;

internal enum TrayState
{
    Idle,
    Unread,
    Blink,
    Paused
}

/// <summary>
/// Tray ikonunu çalışma anında çizer:
///  • Boşta: içi dolu zil (görev çubuğu açık/koyu temasına göre beyaz ya da koyu)
///  • Okunmamış: vurgu renginde dolu zil + kırmızı sayı rozeti ("hap" biçimli, kenarı oyulmuş)
///  • Yanıp sönme: vurgu renginde yuvarlak kare üzerinde beyaz zil
///  • Duraklatıldı: soluk, üstü çizili zil
/// </summary>
internal sealed class TrayIconRenderer : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Dictionary<string, Icon> _cache = new();

    public static int IconSize => Math.Max(16, SystemInformation.SmallIconSize.Width);

    public Icon Get(TrayState state, int unread)
    {
        bool lightTaskbar = Theme.TaskbarLight;
        var accent = Theme.AccentFor(SettingsAccent, dark: true);
        int count = Math.Clamp(unread, 0, 10);
        string key = $"{state}|{count}|{lightTaskbar}|{accent.ToArgb()}|{IconSize}";
        if (_cache.TryGetValue(key, out var icon)) return icon;

        using var bmp = Render(IconSize, state, count, lightTaskbar, accent);
        icon = ToIcon(bmp);
        _cache[key] = icon;
        return icon;
    }

    /// <summary>TrayAppContext ayarlardan günceller.</summary>
    public int SettingsAccent { get; set; }

    public void ClearCache()
    {
        foreach (var i in _cache.Values) i.Dispose();
        _cache.Clear();
    }

    public static Bitmap Render(int s, TrayState state, int count, bool lightTaskbar, Color accent)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        Color fg = lightTaskbar ? Theme.Hex("#1d2430") : Theme.Hex("#e8ebf0");
        bool hasBadge = count > 0;
        float box = hasBadge ? s * 0.84f : s;
        var area = new RectangleF(0, s - box, box, box);
        float unit = box / 24f;

        switch (state)
        {
            case TrayState.Blink:
            {
                using (var tile = Glyphs.RoundedRect(area, box * 0.24f))
                using (var b = new SolidBrush(accent))
                    g.FillPath(b, tile);
                var inner = new RectangleF(area.X + box * 0.13f, area.Y + box * 0.11f, box * 0.74f, box * 0.74f);
                using var bell = Glyphs.Bell(inner);
                using var clap = Glyphs.Clapper(inner);
                g.FillPath(Brushes.White, bell);
                g.FillPath(Brushes.White, clap);
                break;
            }
            case TrayState.Unread:
            {
                using var bell = Glyphs.Bell(area);
                using var clap = Glyphs.Clapper(area);
                using var b = new SolidBrush(accent);
                using var edge = new Pen(accent, Math.Max(0.8f, unit));
                g.FillPath(b, bell);
                g.DrawPath(edge, bell);
                g.FillPath(b, clap);
                break;
            }
            default:
            {
                Color c = state == TrayState.Paused ? Theme.Mix(fg, lightTaskbar ? Color.White : Color.Black, 0.35) : fg;
                using var bell = Glyphs.Bell(area);
                using var clap = Glyphs.Clapper(area);
                using var pen = new Pen(c, Math.Max(1.15f, 2.0f * unit)) { LineJoin = LineJoin.Round };
                using var b = new SolidBrush(c);
                if (state == TrayState.Idle)
                {
                    // Boşta: içi dolu zil (ince çizgili hali küçük boyutta zor seçiliyordu)
                    g.FillPath(b, bell);
                    using var edge = new Pen(c, Math.Max(0.8f, unit));
                    g.DrawPath(edge, bell);
                }
                else
                {
                    g.DrawPath(pen, bell);
                }
                g.FillPath(b, clap);

                if (state == TrayState.Paused)
                {
                    var p1 = new PointF(area.X + 3 * unit, area.Y + 3 * unit);
                    var p2 = new PointF(area.X + 21 * unit, area.Y + 21 * unit);
                    // Çizginin altını oy, sonra çiz → net bir "kapalı" işareti
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var cut = new Pen(Color.Transparent, Math.Max(2.5f, 4.6f * unit)))
                        g.DrawLine(cut, p1, p2);
                    g.CompositingMode = CompositingMode.SourceOver;
                    using var slash = new Pen(c, Math.Max(1.15f, 2.0f * unit)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(slash, p1, p2);
                }
                break;
            }
        }

        if (hasBadge) DrawBadge(g, s, count);
        return bmp;
    }

    private static void DrawBadge(Graphics g, int s, int count)
    {
        string text = count >= 10 ? "9+" : count.ToString();
        float h = Math.Max(9f, s * 0.54f);
        float w = text.Length == 1 ? h : h * 1.38f;
        var r = new RectangleF(s - w, 0, w, h);

        // Rozetin çevresini oy (zilden ayrılsın)
        float m = Math.Max(1f, s / 14f);
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var hole = Glyphs.Pill(RectangleF.Inflate(r, m, m)))
        using (var clear = new SolidBrush(Color.Transparent))
            g.FillPath(clear, hole);
        g.CompositingMode = CompositingMode.SourceOver;

        using (var pill = Glyphs.Pill(r))
        using (var red = new SolidBrush(Theme.Hex("#e5484d")))
            g.FillPath(red, pill);

        // Metni yol olarak çiz ve gerçek sınırlarına göre ortala: küçük boyutlarda da tam ortada durur
        float em = h * (text.Length == 1 ? 0.84f : 0.68f);
        using var family = new FontFamily("Segoe UI");
        using var tp = new GraphicsPath();
        tp.AddString(text, family, (int)FontStyle.Bold, em, PointF.Empty, StringFormat.GenericTypographic);
        var bb = tp.GetBounds();
        using (var mx = new Matrix())
        {
            mx.Translate(r.X + r.Width / 2f - (bb.X + bb.Width / 2f), r.Y + r.Height / 2f - (bb.Y + bb.Height / 2f));
            tp.Transform(mx);
        }
        g.FillPath(Brushes.White, tp);
    }

    public static Icon ToIcon(Bitmap bmp)
    {
        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    public void Dispose() => ClearCache();
}

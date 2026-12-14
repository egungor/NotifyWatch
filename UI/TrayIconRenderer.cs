using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace NotifyWatch.UI;

/// <summary>
/// Tray ikonunu çalışma anında çizer: zil + okunmamış sayısı rozeti + yanıp sönme vurgusu.
/// Üretilen ikonlar önbelleklenir.
/// </summary>
internal sealed class TrayIconRenderer : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Dictionary<(int Count, bool Highlight, bool Paused), Icon> _cache = new();
    private readonly int _size = Math.Max(16, SystemInformation.SmallIconSize.Width);

    public Icon Get(int unread, bool highlight, bool paused)
    {
        var key = (Math.Clamp(unread, 0, 10), highlight, paused);
        if (_cache.TryGetValue(key, out var icon)) return icon;

        icon = Render(key.Item1, highlight, paused);
        _cache[key] = icon;
        return icon;
    }

    private Icon Render(int count, bool highlight, bool paused)
    {
        int s = _size;
        float f = s;

        using var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            if (highlight)
            {
                using var bg = new SolidBrush(Color.FromArgb(255, 255, 128, 0));
                g.FillEllipse(bg, 0, 0, f - 1, f - 1);
            }

            Color fill = paused ? Color.FromArgb(140, 140, 140)
                : highlight ? Color.White
                : count > 0 ? Color.FromArgb(255, 205, 50)
                : Color.FromArgb(230, 230, 230);

            using (var path = BellPath(f))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(Color.FromArgb(70, 70, 70), Math.Max(1f, f / 16f)))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
                g.FillEllipse(brush, f * 0.40f, f * 0.74f, f * 0.20f, f * 0.16f);
                g.DrawEllipse(pen, f * 0.40f, f * 0.74f, f * 0.20f, f * 0.16f);
            }

            if (paused)
            {
                using var slash = new Pen(Color.FromArgb(220, 40, 40), Math.Max(1.5f, f / 9f));
                g.DrawLine(slash, f * 0.12f, f * 0.12f, f * 0.88f, f * 0.88f);
            }

            if (count > 0)
            {
                float d = f * 0.60f;
                var badge = new RectangleF(f - d, 0, d, d);
                using var red = new SolidBrush(Color.FromArgb(232, 17, 35));
                using var border = new Pen(Color.White, Math.Max(1f, f / 20f));
                g.FillEllipse(red, badge);
                g.DrawEllipse(border, badge);

                string text = count >= 10 ? "9+" : count.ToString();
                float px = text.Length == 1 ? d * 0.78f : d * 0.58f;
                using var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                var textRect = badge;
                textRect.Offset(0, f * 0.02f);
                g.DrawString(text, font, Brushes.White, textRect, sf);
            }
        }

        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone(); // Klon kendi handle'ına sahip olur
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    private static GraphicsPath BellPath(float f)
    {
        var p = new GraphicsPath();
        // Kubbe (üst yarım elips), sonra genişleyen etek
        p.AddArc(f * 0.22f, f * 0.10f, f * 0.56f, f * 0.62f, 180, 180);
        p.AddLine(f * 0.78f, f * 0.41f, f * 0.88f, f * 0.76f);
        p.AddLine(f * 0.88f, f * 0.76f, f * 0.12f, f * 0.76f);
        p.AddLine(f * 0.12f, f * 0.76f, f * 0.22f, f * 0.41f);
        p.CloseFigure();
        return p;
    }

    public void Dispose()
    {
        foreach (var icon in _cache.Values) icon.Dispose();
        _cache.Clear();
    }
}

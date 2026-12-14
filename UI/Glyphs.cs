using System.Drawing.Drawing2D;

namespace NotifyWatch.UI;

/// <summary>Vektör zil simgesi (24 birimlik tasarım alanı). Tray ikonu, popup başlığı ve boş durum çizimi kullanır.</summary>
internal static class Glyphs
{
    public static GraphicsPath Bell(RectangleF box)
    {
        var p = new GraphicsPath();
        p.StartFigure();
        p.AddBezier(12f, 2.6f, 8.7f, 2.6f, 6.4f, 5.1f, 6.4f, 8.3f);
        p.AddLine(6.4f, 8.3f, 6.4f, 12.2f);
        p.AddBezier(6.4f, 12.2f, 6.4f, 13.4f, 5.6f, 14.4f, 4.6f, 15.2f);
        p.AddBezier(4.6f, 15.2f, 4.0f, 15.7f, 4.3f, 16.6f, 5.1f, 16.6f);
        p.AddLine(5.1f, 16.6f, 18.9f, 16.6f);
        p.AddBezier(18.9f, 16.6f, 19.7f, 16.6f, 20.0f, 15.7f, 19.4f, 15.2f);
        p.AddBezier(19.4f, 15.2f, 18.4f, 14.4f, 17.6f, 13.4f, 17.6f, 12.2f);
        p.AddLine(17.6f, 12.2f, 17.6f, 8.3f);
        p.AddBezier(17.6f, 8.3f, 17.6f, 5.1f, 15.3f, 2.6f, 12f, 2.6f);
        p.CloseFigure();
        Fit(p, box);
        return p;
    }

    public static GraphicsPath Clapper(RectangleF box)
    {
        var p = new GraphicsPath();
        p.StartFigure();
        p.AddBezier(9.4f, 18.2f, 9.7f, 19.6f, 10.7f, 20.6f, 12f, 20.6f);
        p.AddBezier(12f, 20.6f, 13.3f, 20.6f, 14.3f, 19.6f, 14.6f, 18.2f);
        p.CloseFigure();
        Fit(p, box);
        return p;
    }

    /// <summary>24×24 tasarım koordinatlarını hedef kutuya ölçekler.</summary>
    private static void Fit(GraphicsPath p, RectangleF box)
    {
        using var m = new Matrix();
        m.Translate(box.X, box.Y);
        m.Scale(box.Width / 24f, box.Height / 24f);
        p.Transform(m);
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Yatay hap (pill) şekli.</summary>
    public static GraphicsPath Pill(RectangleF r)
    {
        var p = new GraphicsPath();
        float h = r.Height;
        if (r.Width <= h) { p.AddEllipse(r); return p; }
        p.AddArc(r.X, r.Y, h, h, 90, 180);
        p.AddArc(r.Right - h, r.Y, h, h, 270, 180);
        p.CloseFigure();
        return p;
    }
}

using System.Drawing.Drawing2D;

namespace NotifyWatch.UI;

/// <summary>Tray ve öğe menüleri için tema uyumlu, yuvarlak seçimli menü çizici.</summary>
internal sealed class ModernMenuRenderer : ToolStripRenderer
{
    public static void Apply(ToolStrip strip)
    {
        strip.Renderer = new ModernMenuRenderer();
        strip.Padding = new Padding(4, 6, 4, 6);
        strip.Font = new Font("Segoe UI", 9.5f);
        foreach (ToolStripItem item in strip.Items)
        {
            if (item is ToolStripMenuItem mi) mi.Padding = new Padding(4, 5, 4, 5);
        }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Theme.Current.Panel);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Current.Line);
        var r = e.AffectedBounds;
        e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Ayrı bir resim şeridi çizme: düz arka plan
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(3, 1, e.Item.Width - 6, e.Item.Height - 2);
        using var path = Glyphs.RoundedRect(r, 5);
        using var b = new SolidBrush(Theme.Current.Hover);
        g.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var p = Theme.Current;
        e.TextColor = !e.Item.Enabled ? p.Muted : p.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        var box = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
        using (var path = Glyphs.RoundedRect(box, 4))
        using (var b = new SolidBrush(Theme.Current.Accent))
            g.FillPath(b, path);
        using var pen = new Pen(Theme.Current.AccentText, Math.Max(1.6f, r.Width / 9f))
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };
        g.DrawLines(pen, new[]
        {
            new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
            new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.70f),
            new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.32f)
        });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Current.Line);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Current.Muted;
        base.OnRenderArrow(e);
    }
}

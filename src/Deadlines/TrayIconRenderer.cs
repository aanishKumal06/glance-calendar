using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Deadlines;

/// <summary>Draws the calendar-with-clock icon, with an optional red badge for overdue items.</summary>
internal static class TrayIconRenderer
{
    private static readonly Color Accent = Color.FromArgb(0x2F, 0x6F, 0xEB);
    private static readonly Color Outline = Color.FromArgb(0x33, 0x33, 0x33);
    private static readonly Color BadgeRed = Color.FromArgb(0xE5, 0x48, 0x4D);

    public static Bitmap Draw(int s, int badge)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        float pad = s * 0.06f;
        var body = new RectangleF(pad, pad + s * 0.06f, s - 2 * pad, s - 2 * pad - s * 0.06f);
        float r = s * 0.16f;
        using (var path = RoundRect(body, r))
        {
            using (var white = new SolidBrush(Color.White)) g.FillPath(white, path);
            // Coloured top band.
            var state = g.Save();
            g.SetClip(path);
            using (var band = new SolidBrush(Accent)) g.FillRectangle(band, body.X, body.Y, body.Width, body.Height * 0.3f);
            g.Restore(state);
            using var pen = new Pen(Outline, Math.Max(1f, s / 16f));
            g.DrawPath(pen, path);
        }

        // Clock in the body.
        float cx = s * 0.5f, cy = body.Y + body.Height * 0.63f, cr = body.Height * 0.27f;
        using (var pen = new Pen(Outline, Math.Max(1f, s / 14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawEllipse(pen, cx - cr, cy - cr, 2 * cr, 2 * cr);
            g.DrawLine(pen, cx, cy, cx, cy - cr * 0.6f);
            g.DrawLine(pen, cx, cy, cx + cr * 0.5f, cy);
        }

        if (badge > 0)
        {
            string text = badge > 9 ? "9+" : badge.ToString();
            float br = s * 0.3f;
            var circle = new RectangleF(s - 2 * br, s - 2 * br, 2 * br, 2 * br);
            using (var red = new SolidBrush(BadgeRed)) g.FillEllipse(red, circle);
            using var font = new Font("Segoe UI", br * (text.Length > 1 ? 0.95f : 1.25f), FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var whiteText = new SolidBrush(Color.White);
            g.DrawString(text, font, whiteText, circle, fmt);
        }
        return bmp;
    }

    public static Icon CreateIcon(int size, int badge)
    {
        using var bmp = Draw(size, badge);
        IntPtr h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }

    /// <summary>Writes a multi-size .ico (PNG-compressed entries) for the .exe icon.</summary>
    public static void WriteIco(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var pngs = sizes.Select(sz =>
        {
            using var bmp = Draw(sz, 0);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }).ToList();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var png in pngs) w.Write(png);
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}

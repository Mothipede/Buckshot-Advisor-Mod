using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Draws a <see cref="RefreshJitter"/> over a finished frame (the panel's, the stats window's or a
/// pop-up's), and the soft glow that swells with it.
/// </summary>
internal static class RefreshEffect
{
    /// <summary>
    /// The refresh at <paramref name="t"/> ms over the <paramref name="screen"/> of a finished
    /// <paramref name="frame"/> (everything on the screen already drawn): the sections not on yet are
    /// dark, the rest are drawn again at their brightness and sideways shove, then the dull lines go
    /// over them. Only the screen changes; the frame and its screws stay as they are.
    /// </summary>
    public static void Apply(Bitmap frame, Graphics g, RectangleF screen, RefreshJitter jitter, long t, float scale)
    {
        var area = Rectangle.Round(screen);
        area.Intersect(new Rectangle(Point.Empty, frame.Size));
        if (area.Width < 1 || area.Height < 1) return;
        // The screen as drawn, to put back section by section.
        g.Flush();
        using var shot = frame.Clone(area, PixelFormat.Format32bppPArgb);
        var clip = g.Clip;
        using var path = OverlayPainter.ScreenPath(screen, scale);
        // Dark until each section comes on.
        g.SetClip(path);
        g.FillRectangle(Brushes.Black, area);
        using var light = new ImageAttributes();
        for (int i = 0; i < jitter.Sections.Count; i++)
        {
            var section = jitter.Sections[i];
            float brightness = RefreshJitter.Light(section, t);
            if (brightness <= 0) continue;
            // The last one reaches the bottom, also while a shrinking box is still taller than it was planned for.
            float bottom = i == jitter.Sections.Count - 1 ? area.Bottom : Math.Min(area.Bottom, area.Top + section.Bottom);
            var band = RectangleF.FromLTRB(area.Left, area.Top + section.Top, area.Right, bottom);
            if (band.Height <= 0) continue;
            // Only this band, at its brightness, shoved sideways by what is left of its shift.
            g.SetClip(path);
            g.SetClip(band, CombineMode.Intersect);
            light.SetColorMatrix(new ColorMatrix { Matrix33 = brightness });
            int dx = (int)MathF.Round(RefreshJitter.Offset(section, t));
            g.DrawImage(shot, new Rectangle(area.X + dx, area.Y, area.Width, area.Height), 0, 0, area.Width, area.Height, GraphicsUnit.Pixel, light);
        }
        // Bright line, dull line: every other scanline darker, until they brighten back top to bottom.
        g.SetClip(path);
        float line = 3 * scale; // the scanlines' spacing
        using var dull = new SolidBrush(Color.Black);
        int row = 0;
        for (float y = 0; y < area.Height; y += line, row++)
        {
            if (row % 2 == 0) continue;
            float dim = jitter.LinesDimAt(y, t);
            if (dim <= 0) continue;
            dull.Color = Color.FromArgb((int)(255 * dim), Color.Black);
            g.FillRectangle(dull, area.Left, area.Top + y, area.Width, line);
        }
        g.Clip = clip;
    }

    /// <summary>
    /// A soft glow on the screen only (the green, the text and everything on it; not the frame or
    /// its screws): the screen blurred (shrunk to a quarter and stretched back) and added on top at
    /// <paramref name="amount"/> (0 to 1). It only adds light, so the text stays sharp, and at 0
    /// nothing is drawn at all.
    /// </summary>
    public static void DrawBloom(Bitmap frame, Graphics g, Rectangle screen, float radius, float amount)
    {
        var whole = screen; // the corners are rounded on the whole screen, before it is cut to the frame
        screen.Intersect(new Rectangle(Point.Empty, frame.Size));
        if (screen.Width < 4 || screen.Height < 4) return;
        g.Flush();
        // The blur: the screen at a quarter size, stretched back to full size.
        using var small = new Bitmap(screen.Width / 4, screen.Height / 4, PixelFormat.Format32bppPArgb);
        using (var sg = Graphics.FromImage(small))
        {
            sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            sg.DrawImage(frame, new Rectangle(Point.Empty, small.Size), screen, GraphicsUnit.Pixel);
        }
        using var glow = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppPArgb);
        using (var gg = Graphics.FromImage(glow))
        {
            gg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            gg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            gg.DrawImage(small, new Rectangle(Point.Empty, glow.Size));
        }
        // Added onto the screen's pixels, colour by colour (alpha untouched).
        var area = frame.LockBits(screen, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        var light = glow.LockBits(new Rectangle(Point.Empty, glow.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var cut = CornerMask(screen, whole, radius);
            int rowBytes = screen.Width * 4;
            var px = new byte[rowBytes];
            var add = new byte[rowBytes];
            for (int y = 0; y < screen.Height; y++)
            {
                IntPtr row = area.Scan0 + y * area.Stride;
                System.Runtime.InteropServices.Marshal.Copy(row, px, 0, rowBytes);
                System.Runtime.InteropServices.Marshal.Copy(light.Scan0 + y * light.Stride, add, 0, rowBytes);
                for (int i = 0; i < rowBytes; i += 4)
                {
                    if (cut[y * screen.Width + i / 4]) continue; // the frame shows there
                    int alpha = px[i + 3];
                    for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Min(alpha, px[i + c] + (int)(add[i + c] * amount));
                }
                System.Runtime.InteropServices.Marshal.Copy(px, 0, row, rowBytes);
            }
        }
        finally
        {
            glow.UnlockBits(light);
            frame.UnlockBits(area);
        }
    }

    // The corner mask for the last screen the bloom was drawn on: the same every frame until the size changes.
    private static (Rectangle Screen, Rectangle Whole, float Radius) _maskKey;
    private static bool[]? _mask;

    /// <summary>For each pixel of <paramref name="screen"/>, row by row: whether <see cref="OutsideCorner"/> cuts it off. Worked out once per size.</summary>
    private static bool[] CornerMask(Rectangle screen, Rectangle whole, float radius)
    {
        if (_mask != null && _maskKey == (screen, whole, radius)) return _mask;
        var mask = new bool[screen.Width * screen.Height];
        for (int y = 0; y < screen.Height; y++)
            for (int x = 0; x < screen.Width; x++)
                mask[y * screen.Width + x] = OutsideCorner(screen.X + x, screen.Y + y, whole, radius);
        _mask = mask;
        _maskKey = (screen, whole, radius);
        return mask;
    }

    /// <summary>True for a pixel in a corner of <paramref name="r"/> that its rounding (of <paramref name="radius"/>) cuts off.</summary>
    private static bool OutsideCorner(int x, int y, Rectangle r, float radius)
    {
        // How far the pixel's centre sits into a corner square, from the rounding's centre.
        float cx = x + 0.5f, cy = y + 0.5f;
        float dx = cx < r.Left + radius ? r.Left + radius - cx : cx > r.Right - radius ? cx - (r.Right - radius) : 0;
        float dy = cy < r.Top + radius ? r.Top + radius - cy : cy > r.Bottom - radius ? cy - (r.Bottom - radius) : 0;
        return dx > 0 && dy > 0 && dx * dx + dy * dy > radius * radius;
    }
}

using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Puts a picture on a layered window with per-pixel alpha: the overlay panel, and the stage the
/// cheat hatch's falling screws and swinging panel are drawn on. Fully clear pixels let clicks
/// through to the game underneath.
/// </summary>
internal static class LayeredWindow
{
    /// <summary>
    /// Copies the bitmap into a top-down 32bpp DIB section (premultiplied BGRA, which is what
    /// UpdateLayeredWindow wants) and hands it to the window with per-pixel alpha.
    /// </summary>
    public static void Present(IntPtr handle, Bitmap bmp, Point position)
    {
        // Describe a 32-bit image the size of the bitmap.
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = bmp.Width,
            biHeight = -bmp.Height, // negative = top-down rows, matching GDI+
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };
        // A memory drawing surface with that image selected into it.
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr dib = CreateDIBSection(screenDc, ref header, DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(memDc, dib);
        try
        {
            // LockBits with UserInputBuffer writes the pixels straight into the DIB's memory.
            var target = new BitmapData { Width = bmp.Width, Height = bmp.Height, Stride = bmp.Width * 4, Scan0 = bits, PixelFormat = PixelFormat.Format32bppPArgb };
            var rect = new Rectangle(Point.Empty, bmp.Size);
            bmp.LockBits(rect, ImageLockMode.ReadOnly | ImageLockMode.UserInputBuffer, PixelFormat.Format32bppPArgb, target);
            bmp.UnlockBits(target);

            // Put the image on screen at the given position, blending by each pixel's alpha.
            var dst = new POINT(position.X, position.Y);
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            // Free everything Windows handed us, in reverse order.
            SelectObject(memDc, old);
            DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}

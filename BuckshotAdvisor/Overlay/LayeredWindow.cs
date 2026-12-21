using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Puts a picture on a layered window with per-pixel alpha (see <see cref="LayeredForm"/>): the overlay
/// panel, its pop-ups, and the stage the cheat hatch's falling screws and swinging panel are drawn on. Fully clear pixels let clicks
/// through to the game underneath.
/// A window that presents a picture every frame keeps one of these: its drawing buffer (a memory
/// DC with a DIB section selected into it) is made once and only made again when the size changes.
/// </summary>
internal sealed class LayeredWindow : IDisposable
{
    private IntPtr _memDc, _dib, _old, _bits;
    private Size _size;

    /// <summary>
    /// Copies the bitmap into a top-down 32bpp DIB section (premultiplied BGRA, which is what
    /// UpdateLayeredWindow wants) and hands it to the window with per-pixel alpha.
    /// </summary>
    public void Show(IntPtr handle, Bitmap bmp, Point position)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        try
        {
            // A memory drawing surface the size of the bitmap, kept from the last frame when the size is the same.
            if (_memDc == IntPtr.Zero || _size != bmp.Size) Make(screenDc, bmp.Size);

            // LockBits with UserInputBuffer writes the pixels straight into the DIB's memory.
            var target = new BitmapData { Width = bmp.Width, Height = bmp.Height, Stride = bmp.Width * 4, Scan0 = _bits, PixelFormat = PixelFormat.Format32bppPArgb };
            var rect = new Rectangle(Point.Empty, bmp.Size);
            bmp.LockBits(rect, ImageLockMode.ReadOnly | ImageLockMode.UserInputBuffer, PixelFormat.Format32bppPArgb, target);
            bmp.UnlockBits(target);

            // Put the image on screen at the given position, blending by each pixel's alpha.
            var dst = new POINT(position.X, position.Y);
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(handle, screenDc, ref dst, ref size, _memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // A new buffer of this size, in place of the old one.
    private void Make(IntPtr screenDc, Size size)
    {
        Free();
        // Describe a 32-bit image of that size.
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size.Width,
            biHeight = -size.Height, // negative = top-down rows, matching GDI+
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };
        _memDc = CreateCompatibleDC(screenDc);
        _dib = CreateDIBSection(screenDc, ref header, DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
        _old = SelectObject(_memDc, _dib);
        _size = size;
    }

    // Free everything Windows handed us, in reverse order.
    private void Free()
    {
        if (_memDc == IntPtr.Zero) return;
        SelectObject(_memDc, _old);
        DeleteObject(_dib);
        DeleteDC(_memDc);
        _memDc = _dib = _old = _bits = IntPtr.Zero;
        _size = Size.Empty;
    }

    public void Dispose() => Free();
}

/// <summary>
/// A bare layered window (no border, no taskbar button, placed by hand, scaled by hand from DeviceDpi)
/// that is always on top and never takes the focus when shown: the overlay, the pop-ups and the
/// hatch's stage. Its pictures go on screen through <see cref="Surface"/>.
/// </summary>
internal abstract class LayeredForm : Form
{
    private readonly bool _noActivateOnClick;

    /// <summary>The window's drawing buffer, kept between frames.</summary>
    protected LayeredWindow Surface { get; } = new();

    private readonly bool _takesKeyboard;

    /// <param name="noActivateOnClick">A click doesn't activate it either (WM_MOUSEACTIVATE), so it never takes focus from the game.</param>
    /// <param name="takesKeyboard">
    /// A click on it does take the focus, so it gets what is typed: the bug report pop-up's box. It
    /// still doesn't take it when it shows.
    /// </param>
    protected LayeredForm(bool noActivateOnClick, bool takesKeyboard = false)
    {
        _noActivateOnClick = noActivateOnClick && !takesKeyboard;
        _takesKeyboard = takesKeyboard;
        // A bare, borderless window with no taskbar button.
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // drawn at DeviceDpi by hand
    }

    protected override CreateParams CreateParams
    {
        get
        {
            // Layered (per-pixel alpha), always on top, never takes focus (unless typed into), no taskbar button.
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | (_takesKeyboard ? 0 : WS_EX_NOACTIVATE);
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Puts it back on top of everything (after something else was raised over it).</summary>
    public void KeepOnTop() => SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    protected override void WndProc(ref Message m)
    {
        if (_noActivateOnClick && m.Msg == WM_MOUSEACTIVATE) { m.Result = MA_NOACTIVATE; return; } // never take focus from the game
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Surface.Dispose();
        base.Dispose(disposing);
    }
}

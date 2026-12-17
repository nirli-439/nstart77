using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace RaycastPersonal.Services;

/// <summary>One desktop frame, captured before the selection window takes focus.</summary>
internal sealed class FrozenDesktop : IDisposable
{
    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint target, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, uint operation);
    private readonly Bitmap _pixels;
    public Rectangle Bounds { get; }
    public BitmapSource Image { get; }

    internal FrozenDesktop(Bitmap pixels, Rectangle bounds)
    {
        _pixels = pixels;
        Bounds = bounds;
        var data = pixels.LockBits(new Rectangle(0, 0, pixels.Width, pixels.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            Image = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96,
                PixelFormats.Bgr32, null, data.Scan0, data.Stride * pixels.Height, data.Stride);
            Image.Freeze();
        }
        finally { pixels.UnlockBits(data); }
    }

    public static FrozenDesktop Capture()
    {
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        var pixels = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        try
        {
            using (var graphics = Graphics.FromImage(pixels))
            {
                var source = GetDC(0);
                if (source == 0) throw new System.ComponentModel.Win32Exception("Could not read the desktop");
                try
                {
                    var target = graphics.GetHdc();
                    try
                    {
                        // GDI supports SRCCOPY | CAPTUREBLT (including layered popups),
                        // but Graphics.CopyFromScreen rejects that combined enum value.
                        if (!BitBlt(target, 0, 0, bounds.Width, bounds.Height, source,
                            bounds.Left, bounds.Top, 0x00CC0020u | 0x40000000u))
                            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    }
                    finally { graphics.ReleaseHdc(target); }
                }
                finally { ReleaseDC(0, source); }
            }
            return new FrozenDesktop(pixels, bounds);
        }
        catch { pixels.Dispose(); throw; }
    }

    public Bitmap Crop(Rectangle screenRegion)
    {
        var region = Rectangle.Intersect(Bounds, screenRegion);
        if (region.Width <= 0 || region.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(screenRegion));
        region.Offset(-Bounds.Left, -Bounds.Top);
        return _pixels.Clone(region, PixelFormat.Format32bppRgb);
    }

    public void Dispose() => _pixels.Dispose();
}

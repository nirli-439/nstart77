using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Windows.Threading;
using RaycastPersonal.Services;

internal static class Program
{
    private static void Check(bool passed, string description)
    {
        if (!passed) throw new Exception(description);
        Console.WriteLine($"PASS: {description}");
    }

    [STAThread]
    private static void Main()
    {
        var loader = new RaycastPersonal.Windows.SplashOverlay();
        loader.ApplyAppearance(SplashThemeResolver.Default with { Enabled = false, Minimal = true });
        loader.BeginProgress("Starting browser");
        Check(loader.ProgressPercentage == 0 &&
            ((System.Windows.FrameworkElement)loader.FindName("SplashContent")).Visibility == System.Windows.Visibility.Visible &&
            ((System.Windows.FrameworkElement)loader.FindName("ProgressContent")).Visibility == System.Windows.Visibility.Visible,
            "Settings progress remains visible when decorative splashes are disabled");
        loader.SetProgress(70, "Reading settings");
        loader.SetProgress(40, "Late page event");
        Check(loader.ProgressPercentage == 70 && loader.Status == "Reading settings",
            "out-of-order startup events cannot move percentage or stage backwards");
        loader.SetProgress(100, "Ready");
        Check(((System.Windows.Controls.ProgressBar)loader.FindName("DeterminateProgress")).Value == 100,
            "startup progress reaches 100 percent only at ready");
        loader.BeginProgress("Retrying");
        Check(loader.ProgressPercentage == 0, "retry starts a new progress sequence");

        var uiDispatcher = Dispatcher.CurrentDispatcher;
        var db = new DatabaseService();
        db.Settings["keyRemaps"] = JsonSerializer.Serialize(new[] {
            new { trigger = "CapsLock", enabled = true, action = "send-shortcut", target = "Backspace" },
            new { trigger = "F6", enabled = true, action = "send-shortcut", target = "Backspace" },
            new { trigger = "F7", enabled = true, action = "send-shortcut", target = "CapsLock" }
        });
        using (var service = new WinKeyInterceptorService(db))
        {
            service.Start();
            Check(Win32Native.OwnerDispatcher != uiDispatcher, "keyboard hook uses an independent message loop");
            Check(Win32Native.Deliver(Win32Native.VK_CAPITAL, true) == 0 && Win32Native.Deliver(Win32Native.VK_CAPITAL, false) == 0,
                "CapsLock passes to Windows even when an old CapsLock remap is saved");
            Win32Native.Held.Add(Win32Native.VK_SHIFT);
            Check(Win32Native.Deliver(Win32Native.VK_CAPITAL, true) == 0, "Shift+CapsLock is entirely controlled by Windows");
            Win32Native.Held.Clear();
            service.SetCaptureMode(true);
            Check(Win32Native.Deliver(Win32Native.VK_CAPITAL, true) == 0, "shortcut recording does not intercept CapsLock");
            service.SetCaptureMode(false);
            Check(Win32Native.Deliver(0x76, true) == 0 && !Win32Native.Sent.WaitOne(100),
                "legacy shortcuts that generate CapsLock are ignored");
            Check(Win32Native.Deliver(0x75, true) == 1 && Win32Native.Sent.WaitOne(2000) &&
                Win32Native.Combos.TryDequeue(out var combo) && combo.Key == Win32Native.VK_BACK,
                "other custom key remaps still work");
            Win32Native.Deliver(0x75, false);
        }
        Check(Win32Native.Unhooked, "keyboard hook shuts down cleanly");

        // Distinct colors represent a popup and desktop. The crop must preserve
        // the original frame even after the overlay's image has been built.
        using var pixels = new Bitmap(200, 100, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(pixels))
        {
            graphics.Clear(Color.Navy);
            graphics.FillRectangle(Brushes.Red, 10, 15, 30, 20);
        }
        using var desktop = new FrozenDesktop((Bitmap)pixels.Clone(), new Rectangle(-200, -50, 200, 100));
        using (var graphics = Graphics.FromImage(pixels)) graphics.Clear(Color.Green);
        using var popup = desktop.Crop(new Rectangle(-190, -35, 30, 20));
        Check(popup.Width == 30 && popup.Height == 20 && popup.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb(),
            "frozen crop preserves popup pixels at negative monitor coordinates");
        using var edge = desktop.Crop(new Rectangle(-210, -60, 20, 20));
        Check(edge.Width == 10 && edge.Height == 10, "crop clips to the frozen desktop boundaries");
        Check(desktop.Image.IsFrozen && desktop.Image.PixelWidth == 200 && desktop.Image.PixelHeight == 100,
            "overlay uses an immutable desktop frame at original pixel dimensions");
        using var zeroAlpha = new Bitmap(2, 2, PixelFormat.Format32bppRgb);
        using var opaqueDesktop = new FrozenDesktop((Bitmap)zeroAlpha.Clone(), new Rectangle(0, 0, 2, 2));
        using var opaqueCrop = opaqueDesktop.Crop(new Rectangle(0, 0, 2, 2));
        Check(opaqueCrop.GetPixel(0, 0).A == 255, "desktop crops remain opaque when GDI has no alpha channel");
    }
}

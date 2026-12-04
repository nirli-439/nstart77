using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Image = System.Windows.Controls.Image;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace RaycastPersonal.Windows;

/// <summary>
/// Screenshot feedback: a white flash over the captured area, a camera-shutter
/// sound, and a "fly" animation that shrinks the captured image into the preview HUD.
/// All windows here are click-through, topmost, and close themselves.
/// </summary>
internal static class CaptureEffects
{
    private static byte[]? _shutterWav;

    /// <summary>Plays a short synthesized shutter click (no asset files needed).</summary>
    public static void PlayShutter()
    {
        try
        {
            _shutterWav ??= BuildShutterWav();
            var player = new SoundPlayer(new MemoryStream(_shutterWav));
            player.Play(); // async, fire-and-forget
        }
        catch { }
    }

    /// <summary>White flash over the captured rect (DIPs), fading out quickly.</summary>
    public static void Flash(Rect area)
    {
        var w = MakeOverlay(area);
        w.Background = Brushes.White;
        w.Opacity = 0.85;
        w.Show();
        var fade = new DoubleAnimation(0.85, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        fade.Completed += (_, _) => w.Close();
        w.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>
    /// Shows the captured image at its original place and shrinks it into
    /// <paramref name="to"/> (the HUD thumbnail, DIPs), then calls <paramref name="done"/>.
    /// </summary>
    public static void FlyTo(BitmapSource image, Rect from, Rect to, Action done)
    {
        var w = MakeOverlay(from);
        var img = new Image { Source = image, Stretch = Stretch.Fill };
        var border = new Border
        {
            Child = img,
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45 },
        };
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform(0, 0);
        border.RenderTransform = new TransformGroup { Children = { scale, move } };
        w.Content = border;
        w.Show();

        var dur = TimeSpan.FromMilliseconds(420);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var sx = to.Width / Math.Max(1, from.Width);
        var sy = to.Height / Math.Max(1, from.Height);

        var anim = new DoubleAnimation(1, sx, dur) { EasingFunction = ease };
        anim.Completed += (_, _) =>
        {
            done();
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(120));
            fade.Completed += (_, _) => w.Close();
            w.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, sy, dur) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, to.X - from.X, dur) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, to.Y - from.Y, dur) { EasingFunction = ease });
    }

    private static Window MakeOverlay(Rect area)
    {
        // Big enough to hold the whole flight path: the overlay covers the virtual screen.
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var w = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            ResizeMode = ResizeMode.NoResize,
            IsHitTestVisible = false,
            Left = area.X,
            Top = area.Y,
            Width = Math.Max(1, area.Width),
            Height = Math.Max(1, area.Height),
        };
        _ = vs;
        w.SourceInitialized += (_, _) => MakeClickThrough(w);
        return w;
    }

    private static void MakeClickThrough(Window w)
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    /// <summary>~120 ms two-part shutter: a sharp click then a softer one, from decaying noise.</summary>
    private static byte[] BuildShutterWav()
    {
        const int rate = 44100;
        var samples = new short[(int)(rate * 0.14)];
        var rnd = new Random(77);
        void Burst(int start, int len, double amp, double decay)
        {
            for (var i = 0; i < len && start + i < samples.Length; i++)
            {
                var env = amp * Math.Exp(-i / (rate * decay));
                var v = (rnd.NextDouble() * 2 - 1) * env;
                samples[start + i] = (short)Math.Clamp(samples[start + i] + v * short.MaxValue, short.MinValue, short.MaxValue);
            }
        }
        Burst(0, (int)(rate * 0.05), 0.55, 0.006);
        Burst((int)(rate * 0.06), (int)(rate * 0.07), 0.35, 0.012);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        var dataLen = samples.Length * 2;
        bw.Write("RIFF"u8.ToArray()); bw.Write(36 + dataLen); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
        bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8.ToArray()); bw.Write(dataLen);
        foreach (var s in samples) bw.Write(s);
        bw.Flush();
        return ms.ToArray();
    }
}

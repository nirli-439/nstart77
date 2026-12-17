using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RaycastPersonal.Windows;

/// <summary>
/// Replaces WebView2 controls at runtime: after the browser process died (the old control is closed for good and
/// cannot navigate again) and to free the renderer of a window that has been hidden for a while.
/// </summary>
internal static class WebViewLifecycle
{
    private static readonly TimeSpan IdleUnloadDelay = TimeSpan.FromMinutes(5);

    /// <summary>Disposes <paramref name="old"/> and puts <paramref name="fresh"/> in the same place in its panel.</summary>
    public static T Replace<T>(T old, T fresh) where T : FrameworkElement, IDisposable
    {
        var panel = (System.Windows.Controls.Panel)old.Parent;
        int index = panel.Children.IndexOf(old);
        Grid.SetRow(fresh, Grid.GetRow(old));
        panel.Children.RemoveAt(index);
        try { old.Dispose(); } catch { }
        panel.Children.Insert(index, fresh);
        return fresh;
    }

    /// <summary>Calls <paramref name="unload"/> once the window has been hidden for 5 minutes without being shown again.</summary>
    public static void UnloadWhenIdle(Window window, Action unload)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = IdleUnloadDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (window.IsVisible) return;
            unload();
            Task.Run(Services.MemoryTrim.AfterLargeRelease);
        };
        window.IsVisibleChanged += (_, _) =>
        {
            timer.Stop();
            if (!window.IsVisible) timer.Start();
        };
    }
}

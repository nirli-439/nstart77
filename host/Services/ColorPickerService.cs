using RaycastPersonal.Models;
using RaycastPersonal.Windows;

namespace RaycastPersonal.Services;

public sealed class ColorPickerService
{
    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;

    public ColorPickerService(DatabaseService db, ClipboardMonitorService clipboard)
    {
        _db = db;
        _clipboard = clipboard;
    }

    public Task<ColorHistoryDto?> PickColorAsync()
    {
        var tcs = new TaskCompletionSource<ColorHistoryDto?>();
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var overlay = new ColorPickerOverlay();
            overlay.ColorPicked += (r, g, b) =>
            {
                var hex = $"#{r:X2}{g:X2}{b:X2}";
                var rgb = $"rgb({r}, {g}, {b})";
                var hsl = ToHsl(r, g, b);
                var id = _db.AddColorHistory(hex, rgb, hsl);
                _clipboard.CopyTextToClipboard(hex);
                tcs.TrySetResult(new ColorHistoryDto
                {
                    Id = id,
                    Hex = hex,
                    Rgb = rgb,
                    Hsl = hsl,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            };
            overlay.Cancelled += () => tcs.TrySetResult(null);
            overlay.Show();
            overlay.Activate();
        });
        return tcs.Task;
    }

    private static string ToHsl(byte rByte, byte gByte, byte bByte)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double h = 0, s, l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-6)
        {
            h = s = 0;
        }
        else
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (Math.Abs(max - r) < 1e-6) h = (g - b) / d + (g < b ? 6 : 0);
            else if (Math.Abs(max - g) < 1e-6) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6.0;
        }

        return $"hsl({Math.Round(h * 360)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
}

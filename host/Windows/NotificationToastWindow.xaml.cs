using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace RaycastPersonal.Windows;

public partial class NotificationToastWindow : Window
{
    private readonly DispatcherTimer _autoCloseTimer;
    private readonly Action _onClick;
    private bool _closing;
    public bool IsClosing => _closing;

    public NotificationToastWindow(string title, string body, string kind, Action onClick, double durationSeconds = 6)
    {
        InitializeComponent();
        _onClick = onClick;

        TitleText.Text = title;
        BodyText.Text = body;
        ApplyKindStyle(kind);

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(durationSeconds) };
        _autoCloseTimer.Tick += (_, _) => Dismiss();

        Loaded += (_, _) =>
        {
            PositionBottomRight();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            _autoCloseTimer.Start();
        };
    }

    public void UpdateContent(string title, string body)
    {
        TitleText.Text = title;
        BodyText.Text = body;
        _autoCloseTimer.Stop();
        if (!_closing) _autoCloseTimer.Start();
    }

    private void ApplyKindStyle(string kind)
    {
        (string glyph, Color accent) = kind switch
        {
            "update" => ("\u2B07", Color.FromRgb(16, 185, 129)),
            "new-apps" => ("\u2728", Color.FromRgb(96, 165, 250)),
            _ => ("\u2726", Color.FromRgb(255, 99, 99)),
        };

        IconGlyph.Text = glyph;
        IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(
            (byte)Math.Min(255, accent.R + 40),
            (byte)Math.Min(255, accent.G + 40),
            (byte)Math.Min(255, accent.B + 40)));
        IconBadge.Background = new SolidColorBrush(Color.FromArgb(48, accent.R, accent.G, accent.B));
        IconBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(88, accent.R, accent.G, accent.B));
    }

    private void PositionBottomRight()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        Left = wa.Right - ActualWidth - 18;
        Top = wa.Bottom - ActualHeight - 18;
    }

    private void Card_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoCloseTimer.Stop();
    }

    private void Card_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_closing) _autoCloseTimer.Start();
    }

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        Dismiss();
        _onClick();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Dismiss();
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        _autoCloseTimer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            try { Close(); } catch { }
        };
        BeginAnimation(OpacityProperty, fade);
    }
}

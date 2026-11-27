using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace RaycastPersonal.Windows;

public partial class RegionCaptureOverlay : Window
{
    private Point _start;
    private bool _dragging;
    private bool _done;

    public event Action<int, int, int, int>? RegionSelected;
    public event Action? Cancelled;

    public RegionCaptureOverlay()
    {
        InitializeComponent();
        var bounds = SystemInformation.VirtualScreen;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, _) => Cancel();
        KeyDown += OnKey;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Cancel();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(this);
        _dragging = true;
        SelectionBox.Visibility = Visibility.Visible;
        HintPill.Visibility = Visibility.Collapsed;
        UpdateBox(_start);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateBox(e.GetPosition(this));
    }

    private void UpdateBox(Point cur)
    {
        double x = Math.Min(_start.X, cur.X);
        double y = Math.Min(_start.Y, cur.Y);
        double w = Math.Abs(cur.X - _start.X);
        double h = Math.Abs(cur.Y - _start.Y);
        Canvas.SetLeft(SelectionBox, x);
        Canvas.SetTop(SelectionBox, y);
        SelectionBox.Width = w;
        SelectionBox.Height = h;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging || _done) return;
        _dragging = false;
        _done = true;

        var cur = e.GetPosition(this);
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int x = (int)Math.Round((Left + Math.Min(_start.X, cur.X)) * scaleX);
        int y = (int)Math.Round((Top + Math.Min(_start.Y, cur.Y)) * scaleY);
        int w = (int)Math.Round(Math.Abs(cur.X - _start.X) * scaleX);
        int h = (int)Math.Round(Math.Abs(cur.Y - _start.Y) * scaleY);

        Close();
        if (w >= 6 && h >= 6)
            RegionSelected?.Invoke(x, y, w, h);
        else
            Cancelled?.Invoke();
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
        Cancelled?.Invoke();
    }
}

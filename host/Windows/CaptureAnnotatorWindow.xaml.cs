using RaycastPersonal.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Brushes = System.Windows.Media.Brushes;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Path = System.IO.Path;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace RaycastPersonal.Windows;

public partial class CaptureAnnotatorWindow : Window
{
    private readonly string _imagePath;
    private readonly ClipboardMonitorService _clipboard;
    private string _tool = "arrow";
    private Color _color = (Color)ColorConverter.ConvertFromString("#FF6363");
    private double _strokeSize = 4.5;

    private bool _drawing;
    private Point _start;
    private UIElement? _activeElement;
    private Polyline? _activePolyline;
    private readonly List<UIElement> _history = new();

    public CaptureAnnotatorWindow(string imagePath, ClipboardMonitorService clipboard)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _clipboard = clipboard;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(imagePath);
        bmp.EndInit();
        bmp.Freeze();

        BaseImage.Source = bmp;
        StageGrid.Width = bmp.PixelWidth;
        StageGrid.Height = bmp.PixelHeight;
        DrawCanvas.Width = bmp.PixelWidth;
        DrawCanvas.Height = bmp.PixelHeight;

        Width = Math.Clamp(bmp.PixelWidth + 120, 760, SystemParameters.WorkArea.Width * 0.9);
        Height = Math.Clamp(bmp.PixelHeight + 150, 500, SystemParameters.WorkArea.Height * 0.9);
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string t) return;
        _tool = t;
        foreach (var b in new[] { BtnPen, BtnHighlighter, BtnArrow, BtnRect, BtnText, BtnRedact })
            b.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        btn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF6363"));
        StatusText.Text = $"Tool: {t.ToUpperInvariant()} · Ctrl+Z Undo · Ctrl+C Copy & Done · Esc Close";
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string hex) return;
        _color = (Color)ColorConverter.ConvertFromString(hex);
        foreach (var b in new[] { ColRed, ColYellow, ColGreen, ColBlue, ColWhite })
            b.BorderBrush = Brushes.Transparent;
        btn.BorderBrush = Brushes.White;
    }

    private void Size_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string s) return;
        if (double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var val))
            _strokeSize = val;
        foreach (var b in new[] { BtnSizeS, BtnSizeM, BtnSizeL })
            b.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        btn.Background = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(DrawCanvas);

        if (_tool == "text")
        {
            PlaceTextBox(_start);
            return;
        }

        _drawing = true;
        DrawCanvas.CaptureMouse();

        if (_tool == "pen" || _tool == "highlighter")
        {
            var isHi = _tool == "highlighter";
            var brush = isHi
                ? new SolidColorBrush(Color.FromArgb(0x78, _color.R, _color.G, _color.B))
                : new SolidColorBrush(_color);
            _activePolyline = new Polyline
            {
                Stroke = brush,
                StrokeThickness = isHi ? _strokeSize * 4.2 : _strokeSize,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            _activePolyline.Points.Add(_start);
            _activeElement = _activePolyline;
            DrawCanvas.Children.Add(_activePolyline);
            _history.Add(_activePolyline);
        }
        else if (_tool == "rect" || _tool == "redact")
        {
            var rect = new Rectangle
            {
                Stroke = _tool == "redact" ? Brushes.Black : new SolidColorBrush(_color),
                StrokeThickness = _tool == "redact" ? 0 : _strokeSize,
                Fill = _tool == "redact" ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : Brushes.Transparent,
                RadiusX = 3,
                RadiusY = 3
            };
            Canvas.SetLeft(rect, _start.X);
            Canvas.SetTop(rect, _start.Y);
            _activeElement = rect;
            DrawCanvas.Children.Add(rect);
            _history.Add(rect);
        }
        else if (_tool == "arrow")
        {
            var arrowPath = new System.Windows.Shapes.Path
            {
                Stroke = new SolidColorBrush(_color),
                Fill = new SolidColorBrush(_color),
                StrokeThickness = _strokeSize,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            _activeElement = arrowPath;
            DrawCanvas.Children.Add(arrowPath);
            _history.Add(arrowPath);
        }
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_drawing) return;
        var cur = e.GetPosition(DrawCanvas);

        if ((_tool == "pen" || _tool == "highlighter") && _activePolyline != null)
        {
            _activePolyline.Points.Add(cur);
        }
        else if ((_tool == "rect" || _tool == "redact") && _activeElement is Rectangle rect)
        {
            double x = Math.Min(_start.X, cur.X);
            double y = Math.Min(_start.Y, cur.Y);
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            rect.Width = Math.Max(1, Math.Abs(cur.X - _start.X));
            rect.Height = Math.Max(1, Math.Abs(cur.Y - _start.Y));
        }
        else if (_tool == "arrow" && _activeElement is System.Windows.Shapes.Path arrow)
        {
            arrow.Data = BuildArrowGeometry(_start, cur, Math.Max(12, _strokeSize * 3.5));
        }
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawing) return;
        _drawing = false;
        _activeElement = null;
        _activePolyline = null;
        DrawCanvas.ReleaseMouseCapture();
    }

    private void PlaceTextBox(Point pos)
    {
        var tb = new System.Windows.Controls.TextBox
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x14, 0x14, 0x18)),
            Foreground = new SolidColorBrush(_color),
            BorderBrush = new SolidColorBrush(_color),
            BorderThickness = new Thickness(1),
            FontSize = Math.Max(15, _strokeSize * 3.8),
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(6, 2, 6, 2),
            MinWidth = 90,
            AcceptsReturn = false
        };
        Canvas.SetLeft(tb, pos.X);
        Canvas.SetTop(tb, pos.Y);
        DrawCanvas.Children.Add(tb);
        _history.Add(tb);
        tb.Focus();

        void Commit()
        {
            if (string.IsNullOrWhiteSpace(tb.Text))
            {
                DrawCanvas.Children.Remove(tb);
                _history.Remove(tb);
                return;
            }
            var label = new TextBlock
            {
                Text = tb.Text,
                Foreground = new SolidColorBrush(_color),
                FontSize = tb.FontSize,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(4, 1, 4, 1),
                Background = new SolidColorBrush(Color.FromArgb(0xAA, 0x14, 0x14, 0x18))
            };
            Canvas.SetLeft(label, Canvas.GetLeft(tb));
            Canvas.SetTop(label, Canvas.GetTop(tb));
            var idx = _history.IndexOf(tb);
            DrawCanvas.Children.Remove(tb);
            DrawCanvas.Children.Add(label);
            if (idx >= 0) _history[idx] = label;
        }

        tb.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) { ke.Handled = true; Commit(); }
            else if (ke.Key == Key.Escape) { ke.Handled = true; DrawCanvas.Children.Remove(tb); _history.Remove(tb); }
        };
        tb.LostFocus += (_, _) => Commit();
    }

    private static Geometry BuildArrowGeometry(Point start, Point end, double headLen)
    {
        var g = new GeometryGroup();
        g.Children.Add(new LineGeometry(start, end));
        double angle = Math.Atan2(end.Y - start.Y, end.X - start.X);
        double a1 = angle + Math.PI * 0.82;
        double a2 = angle - Math.PI * 0.82;
        var p1 = new Point(end.X + headLen * Math.Cos(a1), end.Y + headLen * Math.Sin(a1));
        var p2 = new Point(end.X + headLen * Math.Cos(a2), end.Y + headLen * Math.Sin(a2));
        g.Children.Add(new LineGeometry(end, p1));
        g.Children.Add(new LineGeometry(end, p2));
        return g;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count == 0) return;
        var last = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        DrawCanvas.Children.Remove(last);
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        DrawCanvas.Children.Clear();
        _history.Clear();
    }

    private RenderTargetBitmap RenderFlattened()
    {
        StageGrid.Measure(new System.Windows.Size(StageGrid.Width, StageGrid.Height));
        StageGrid.Arrange(new Rect(0, 0, StageGrid.Width, StageGrid.Height));
        StageGrid.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)StageGrid.Width, (int)StageGrid.Height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(StageGrid);
        return rtb;
    }

    private void SaveFlattenedTo(string targetPath, RenderTargetBitmap rtb)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write);
        enc.Save(fs);
    }

    private void CopyDone_Click(object sender, RoutedEventArgs e)
    {
        var rtb = RenderFlattened();
        SaveFlattenedTo(_imagePath, rtb);
        _clipboard.SuppressNextUpdate();
        Clipboard.SetImage(rtb);
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var rtb = RenderFlattened();
        SaveFlattenedTo(_imagePath, rtb);
        var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(pics);
        var dst = Path.Combine(pics, Path.GetFileName(_imagePath));
        SaveFlattenedTo(dst, rtb);
        BtnSave.Content = "Saved!";
        StatusText.Text = $"Saved to {dst}";
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) Undo_Click(this, new RoutedEventArgs());
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) CopyDone_Click(this, new RoutedEventArgs());
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save_Click(this, new RoutedEventArgs());
    }
}

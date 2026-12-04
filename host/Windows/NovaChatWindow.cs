using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using RaycastPersonal.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using FontFamily = System.Windows.Media.FontFamily;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FlowDirection = System.Windows.FlowDirection;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using Screen = System.Windows.Forms.Screen;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace RaycastPersonal.Windows;

/// <summary>
/// Nova's notification chat: incoming Windows notifications pop up as chat bubbles stacked next to Nova
/// (messages from the same sender join one bubble), and a chat panel lists the recent ones. Never takes focus.
/// Placement is in physical pixels relative to Nova's window, like Nova itself.
/// </summary>
public sealed class NovaChatWindow : Window
{
    private const int MaxBubbles = 4;

    public event Action<ChatNotification>? OpenRequested;
    public event Action<ChatNotification>? DismissRequested;
    public event Action<ChatNotification>? MuteRequested;
    public event Action? ClearAllRequested;
    public event Action? HistoryOpened;

    private static readonly Brush BubbleBg = Frozen(new SolidColorBrush(Color.FromArgb(0xF7, 0x1A, 0x1A, 0x22)));
    private static readonly Brush BubbleBorder = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xA7, 0x8B, 0xFA)));
    private static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0xC4, 0xB5, 0xFD)));
    private static readonly Brush TextMain = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF5)));
    private static readonly Brush TextDim = Frozen(new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)));
    private static readonly Brush ButtonBg = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    private static readonly Regex RtlChars = new("[֐-ࣿיִ-﷿ﹰ-﻿]", RegexOptions.Compiled);

    private readonly Func<System.Drawing.Rectangle?> _novaRect;
    private readonly StackPanel _root;
    private readonly StackPanel _bubbles;
    private readonly Border _pill;
    private readonly TextBlock _pillText;
    private readonly List<ChatBubble> _live = new();
    private readonly DispatcherTimer _follow;
    private Border? _history;
    private bool _hovered;
    private bool _above = true, _alignRight = true;
    private System.Drawing.Rectangle _lastAnchor;
    private DateTime _historyLeftAt = DateTime.MaxValue;

    public bool IsHistoryOpen => _history != null;

    public NovaChatWindow(Func<System.Drawing.Rectangle?> novaRect)
    {
        _novaRect = novaRect;
        Title = "nstart77 Notifications";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _pillText = new TextBlock { Foreground = Accent, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var pillRow = new StackPanel { Orientation = Orientation.Horizontal };
        pillRow.Children.Add(_pillText);
        _pill = new Border
        {
            Background = BubbleBg,
            BorderBrush = BubbleBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 4, 6, 4),
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed,
            Child = pillRow,
        };
        pillRow.Children.Add(SmallButton("Chat", "Open the notification chat", () => ShowHistoryFromBubbles()));
        pillRow.Children.Add(SmallButton("Clear", "Hide these bubbles (they stay in the chat)", () => HideBubbles()));

        _bubbles = new StackPanel();
        _root = new StackPanel { Margin = new Thickness(8), Width = 344 };
        _root.Children.Add(_pill);
        _root.Children.Add(_bubbles);
        Content = _root;

        MouseEnter += (_, _) => { _hovered = true; _historyLeftAt = DateTime.MaxValue; foreach (var b in _live) b.Pause(); };
        MouseLeave += (_, _) =>
        {
            _hovered = false;
            foreach (var b in _live) b.Resume();
            if (_history != null) _historyLeftAt = DateTime.Now;
        };

        // Follow Nova when it moves (drag, size change, its bubble opening) and auto-close an abandoned chat panel.
        _follow = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _follow.Tick += (_, _) =>
        {
            if (_history != null && !_hovered && DateTime.Now - _historyLeftAt > TimeSpan.FromSeconds(12)) { HideHistory(); return; }
            var a = Anchor();
            if (a != _lastAnchor) Reposition();
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Loaded);
    }

    // ---------- Bubbles ----------

    public void AddBubble(ChatNotification n)
    {
        if (_history != null)
        {
            // The chat is open: the message lands there instead of as a bubble.
            AppendToHistory(n);
            return;
        }
        EnsureShown();
        // Same app and sender as the newest bubble: add a line to it, like a chat thread.
        var last = _live.LastOrDefault();
        if (last != null && last.Matches(n) && DateTime.Now - last.UpdatedAt < TimeSpan.FromMinutes(3))
        {
            last.Append(n);
            UpdatePill();
            return;
        }
        var bubble = new ChatBubble(this, n);
        _live.Add(bubble);
        _bubbles.Children.Add(bubble.View);
        while (_live.Count > MaxBubbles) RemoveBubbleView(_live[0], animate: false);
        bubble.Enter(_above);
        if (_hovered) bubble.Pause();
        UpdatePill();
    }

    public void RemoveBubble(ChatNotification n)
    {
        foreach (var b in _live.Where(b => b.Items.Contains(n)).ToList())
        {
            b.Items.Remove(n);
            if (b.Items.Count == 0) RemoveBubbleView(b, animate: true);
            else b.Rebuild();
        }
        RemoveFromHistory(n);
    }

    public void RemoveBubblesFrom(string appId)
    {
        foreach (var b in _live.Where(b => string.Equals(b.AppId, appId, StringComparison.OrdinalIgnoreCase)).ToList())
            RemoveBubbleView(b, animate: true);
    }

    private void RemoveBubbleView(ChatBubble b, bool animate)
    {
        if (!_live.Remove(b)) return;
        b.Stop();
        void Drop()
        {
            _bubbles.Children.Remove(b.View);
            UpdatePill();
            HideIfEmpty();
        }
        if (!animate) { Drop(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170));
        fade.Completed += (_, _) => Drop();
        b.View.BeginAnimation(OpacityProperty, fade);
    }

    private void HideBubbles()
    {
        foreach (var b in _live.ToList()) RemoveBubbleView(b, animate: true);
    }

    public void HideAll()
    {
        foreach (var b in _live.ToList()) RemoveBubbleView(b, animate: false);
        HideHistory();
    }

    private void UpdatePill()
    {
        int msgs = _live.Sum(b => b.Items.Count);
        _pill.Visibility = _live.Count >= 2 && _history == null ? Visibility.Visible : Visibility.Collapsed;
        _pillText.Text = $"{msgs} new";
    }

    private void HideIfEmpty()
    {
        if (_live.Count == 0 && _history == null && IsVisible)
        {
            _follow.Stop();
            Hide();
        }
    }

    private void EnsureShown()
    {
        if (!IsVisible)
        {
            Opacity = 1;
            Show();
        }
        _follow.Start();
        UpdateLayout();
        Reposition();
    }

    // ---------- Chat panel (history) ----------

    private StackPanel? _historyList;
    private ScrollViewer? _historyScroll;
    private TextBlock? _historyCount;
    private List<ChatNotification> _historyItems = new();

    private void ShowHistoryFromBubbles() => ShowHistory(NotificationChatService.Current?.History ?? Array.Empty<ChatNotification>());

    public void ShowHistory(IReadOnlyList<ChatNotification> items)
    {
        HideBubbles();
        _historyItems = items.ToList();
        if (_history == null)
        {
            _history = BuildHistoryPanel();
            ArrangeChildren();
        }
        RenderHistory();
        UpdatePill();
        EnsureShown();
        _historyLeftAt = _hovered ? DateTime.MaxValue : DateTime.Now.AddSeconds(8); // a little extra time before auto-close
        _history.Opacity = 0;
        _history.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        HistoryOpened?.Invoke();
        Dispatcher.BeginInvoke(() => _historyScroll?.ScrollToEnd(), DispatcherPriority.Loaded);
    }

    public void HideHistory()
    {
        if (_history == null) return;
        _history = null;
        ArrangeChildren();
        _historyList = null;
        _historyScroll = null;
        _historyCount = null;
        _historyLeftAt = DateTime.MaxValue;
        HideIfEmpty();
    }

    private void AppendToHistory(ChatNotification n)
    {
        if (!_historyItems.Contains(n)) _historyItems.Add(n);
        n.Read = true;
        RenderHistory();
        Dispatcher.BeginInvoke(() => _historyScroll?.ScrollToEnd(), DispatcherPriority.Loaded);
    }

    private void RemoveFromHistory(ChatNotification n)
    {
        if (_history == null || !_historyItems.Remove(n)) return;
        RenderHistory();
    }

    private Border BuildHistoryPanel()
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock { Text = "Notifications", Foreground = Accent, FontSize = 13, FontWeight = FontWeights.SemiBold });
        _historyCount = new TextBlock { Foreground = TextDim, FontSize = 11, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_historyCount);
        header.Children.Add(titleRow);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(SmallButton("Clear all", "Remove all notifications (also from Windows' Notification Center)", () => ClearAllRequested?.Invoke()));
        buttons.Children.Add(SmallButton("✕", "Close", HideHistory));
        Grid.SetColumn(buttons, 1);
        header.Children.Add(buttons);

        _historyList = new StackPanel();
        _historyScroll = new ScrollViewer
        {
            Content = _historyList,
            MaxHeight = 460,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(_historyScroll);
        return new Border
        {
            Background = BubbleBg,
            BorderBrush = BubbleBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12, 10, 8, 10),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black },
            Child = stack,
        };
    }

    private void RenderHistory()
    {
        if (_historyList == null || _historyCount == null) return;
        _historyList.Children.Clear();
        _historyCount.Text = _historyItems.Count == 0 ? "" : $"{_historyItems.Count}";
        if (_historyItems.Count == 0)
        {
            _historyList.Children.Add(new TextBlock
            {
                Text = "All quiet. Notifications from your apps show up here.",
                Foreground = TextDim,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 6, 6, 8),
            });
            return;
        }
        // Messenger layout: a day divider, then runs of messages from the same app under one avatar.
        DateTime? day = null;
        string? lastApp = null;
        DateTime lastAt = DateTime.MinValue;
        foreach (var n in _historyItems.OrderBy(n => n.At))
        {
            if (day != n.At.Date)
            {
                day = n.At.Date;
                lastApp = null;
                _historyList.Children.Add(new TextBlock
                {
                    Text = DayLabel(n.At),
                    Foreground = TextDim,
                    FontSize = 10.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 6),
                });
            }
            bool newRun = !string.Equals(lastApp, n.AppId + "|" + n.AppName, StringComparison.Ordinal) || n.At - lastAt > TimeSpan.FromMinutes(10);
            lastApp = n.AppId + "|" + n.AppName;
            lastAt = n.At;
            _historyList.Children.Add(HistoryMessage(n, newRun));
        }
    }

    private FrameworkElement HistoryMessage(ChatNotification n, bool showHeader)
    {
        var grid = new Grid { Margin = new Thickness(0, showHeader ? 8 : 3, 4, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (showHeader)
        {
            var av = Avatar(n, 26);
            av.VerticalAlignment = VerticalAlignment.Top;
            av.Margin = new Thickness(0, 16, 0, 0);
            grid.Children.Add(av);
        }
        var col = new StackPanel();
        if (showHeader)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 3) };
            head.Children.Add(new TextBlock { Text = n.AppName, Foreground = Accent, FontSize = 11, FontWeight = FontWeights.SemiBold });
            head.Children.Add(new TextBlock { Text = "  " + n.At.ToString("HH:mm"), Foreground = TextDim, FontSize = 10.5 });
            col.Children.Add(head);
        }
        var msg = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(showHeader ? 4 : 12, 12, 12, 12),
            Padding = new Thickness(10, 6, 10, 7),
            Cursor = Cursors.Hand,
            ToolTip = "Click to open " + n.AppName,
            Child = MessageText(n, 13, maxLines: 6),
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
        actions.Children.Add(SmallButton("Copy", "Copy the text", () => CopyText(n)));
        if (!string.IsNullOrEmpty(n.AppId))
            actions.Children.Add(SmallButton("Mute app", $"No more bubbles from {n.AppName} (still listed here)", () => MuteRequested?.Invoke(n)));
        actions.Children.Add(SmallButton("Dismiss", "Remove (also from Windows' Notification Center)", () => DismissRequested?.Invoke(n)));
        col.Children.Add(msg);
        col.Children.Add(actions);
        col.MouseEnter += (_, _) => actions.Visibility = Visibility.Visible;
        col.MouseLeave += (_, _) => actions.Visibility = Visibility.Collapsed;
        msg.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenRequested?.Invoke(n); };
        Grid.SetColumn(col, 1);
        grid.Children.Add(col);
        return grid;
    }

    private static string DayLabel(DateTime at)
    {
        if (at.Date == DateTime.Today) return "Today";
        if (at.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        return at.ToString("ddd, d MMM");
    }

    private static void CopyText(ChatNotification n)
    {
        try { System.Windows.Clipboard.SetText(string.IsNullOrEmpty(n.Body) ? n.Title : $"{n.Title}\n{n.Body}"); } catch { }
    }

    // ---------- Shared pieces ----------

    internal static FrameworkElement MessageText(ChatNotification n, double size, int maxLines, bool includeTitle = true)
    {
        var panel = new StackPanel();
        bool rtl = RtlChars.IsMatch(n.Title + n.Body);
        panel.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (includeTitle && !string.IsNullOrEmpty(n.Title))
            panel.Children.Add(new TextBlock
            {
                Text = n.Title,
                Foreground = TextMain,
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = size * 1.4 * 2,
            });
        if (!string.IsNullOrEmpty(n.Body))
            panel.Children.Add(new TextBlock
            {
                Text = n.Body,
                Foreground = TextMain,
                Opacity = 0.9,
                FontSize = size - 0.5,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                LineHeight = (size - 0.5) * 1.38,
                MaxHeight = (size - 0.5) * 1.38 * maxLines,
                Margin = new Thickness(0, 1, 0, 0),
            });
        return panel;
    }

    internal static FrameworkElement Avatar(ChatNotification n, double size)
    {
        if (n.Icon != null)
        {
            var img = new Image { Source = n.Icon, Width = size - 6, Height = size - 6, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2),
                Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
                Child = img,
            };
        }
        var name = string.IsNullOrWhiteSpace(n.AppName) ? "?" : n.AppName.Trim();
        uint h = 2166136261;
        foreach (var c in name) h = (h ^ c) * 16777619;
        var hue = h % 360;
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = new SolidColorBrush(FromHsl(hue, 0.55, 0.42)),
            Child = new TextBlock
            {
                Text = char.ToUpperInvariant(name[0]).ToString(),
                Foreground = Brushes.White,
                FontSize = size * 0.46,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    internal static Button SmallButton(string text, string tip, Action onClick)
    {
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "Bd";
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        var tpl = new ControlTemplate(typeof(Button)) { VisualTree = bd };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.8, "Bd"));
        tpl.Triggers.Add(hover);
        var b = new Button
        {
            Content = text,
            ToolTip = tip,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE7)),
            Background = ButtonBg,
            FontSize = 11,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = Cursors.Hand,
            Focusable = false,
            Template = tpl,
        };
        b.Click += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    // ---------- Placement (physical pixels, next to Nova) ----------

    private System.Drawing.Rectangle Anchor()
    {
        if (_novaRect() is { } r && r.Width > 0) return r;
        var wa = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        return new System.Drawing.Rectangle(wa.Right - 12, wa.Bottom - 12, 1, 1);
    }

    private void Reposition()
    {
        if (!IsVisible) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var a = Anchor();
        _lastAnchor = a;
        var screen = Screen.FromRectangle(a);
        var wa = screen.WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);

        bool alignRight = a.Left + a.Width / 2 >= wa.Left + wa.Width / 2;
        bool above = a.Top - h >= wa.Top || a.Top - wa.Top >= wa.Bottom - a.Bottom;
        if (alignRight != _alignRight || above != _above)
        {
            _alignRight = alignRight;
            _above = above;
            foreach (var b in _live) b.ApplyShape(_above, _alignRight);
            _pill.HorizontalAlignment = alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            ArrangeChildren();
        }
        int x = alignRight ? a.Right - w : a.Left;
        int y = _above ? a.Top - h + (int)(6 * dpi.DpiScaleY) : a.Bottom - (int)(6 * dpi.DpiScaleY);
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - w));
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Newest bubble sits closest to Nova: bubbles last when above Nova, first when below.</summary>
    private void ArrangeChildren()
    {
        _root.Children.Clear();
        var order = new List<UIElement> { _pill };
        if (_history != null) order.Add(_history);
        order.Add(_bubbles);
        if (!_above) order.Reverse();
        foreach (var el in order) _root.Children.Add(el);
    }

    internal bool Above => _above;
    internal bool AlignRight => _alignRight;

    internal void BubbleTimedOut(ChatBubble b) => RemoveBubbleView(b, animate: true);
    internal void BubbleOpen(ChatNotification n) => OpenRequested?.Invoke(n);
    internal void BubbleDismiss(ChatBubble b)
    {
        // Hides the bubble only; "Dismiss" in the chat panel removes it from Windows too.
        RemoveBubbleView(b, animate: true);
    }
    internal void BubbleMute(ChatNotification n) => MuteRequested?.Invoke(n);
    internal void BubbleChat() => ShowHistoryFromBubbles();

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hWnd, nint after, int x, int y, int cx, int cy, uint flags);
}

/// <summary>One chat bubble: an app avatar, the app name and time, and one or more messages from the same sender.</summary>
internal sealed class ChatBubble
{
    private readonly NovaChatWindow _owner;
    private readonly DispatcherTimer _timer;
    private readonly Border _card;
    private readonly StackPanel _messages;
    private readonly TextBlock _meta;
    private readonly StackPanel _actions;
    private readonly FrameworkElement _avatar;
    private readonly Grid _row;

    public List<ChatNotification> Items { get; } = new();
    public FrameworkElement View => _row;
    public DateTime UpdatedAt { get; private set; } = DateTime.Now;
    public string AppId => Items.FirstOrDefault()?.AppId ?? "";

    public ChatBubble(NovaChatWindow owner, ChatNotification first)
    {
        _owner = owner;
        Items.Add(first);
        _timer = new DispatcherTimer();
        _timer.Tick += (_, _) => { _timer.Stop(); _owner.BubbleTimedOut(this); };

        _avatar = NovaChatWindow.Avatar(first, 32);
        _avatar.VerticalAlignment = VerticalAlignment.Bottom;

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var app = new TextBlock
        {
            Text = first.AppName,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0xB5, 0xFD)),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _meta = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)), FontSize = 10.5, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(_meta, 1);
        head.Children.Add(app);
        head.Children.Add(_meta);

        _messages = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        _actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, -4, 0), Visibility = Visibility.Collapsed };
        _actions.Children.Add(NovaChatWindow.SmallButton("Open", "Open the app", () => _owner.BubbleOpen(Items.Last())));
        if (!string.IsNullOrEmpty(first.AppId))
            _actions.Children.Add(NovaChatWindow.SmallButton("Mute", $"No more bubbles from {first.AppName} (still in the chat)", () => _owner.BubbleMute(first)));
        _actions.Children.Add(NovaChatWindow.SmallButton("Chat", "Open the notification chat", () => _owner.BubbleChat()));
        _actions.Children.Add(NovaChatWindow.SmallButton("✕", "Hide", () => _owner.BubbleDismiss(this)));

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(_messages);
        body.Children.Add(_actions);
        _card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF7, 0x1A, 0x1A, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xA7, 0x8B, 0xFA)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 10),
            Cursor = Cursors.Hand,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.42, Color = Colors.Black },
            Child = body,
        };
        _card.MouseLeftButtonUp += (_, e) => { if (!e.Handled) _owner.BubbleOpen(Items.Last()); };

        _row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.Children.Add(_avatar);
        _row.Children.Add(_card);
        _row.MouseEnter += (_, _) => _actions.Visibility = Visibility.Visible;
        _row.MouseLeave += (_, _) => _actions.Visibility = Visibility.Collapsed;
        _row.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform() } };

        ApplyShape(owner.Above, owner.AlignRight);
        Rebuild();
    }

    public bool Matches(ChatNotification n) =>
        Items.Count > 0 && string.Equals(Items[0].AppId, n.AppId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(Items[0].AppName, n.AppName, StringComparison.Ordinal)
                        && string.Equals(Items[0].Title, n.Title, StringComparison.Ordinal);

    public void Append(ChatNotification n)
    {
        Items.Add(n);
        UpdatedAt = DateTime.Now;
        Rebuild();
        Restart();
        // A small "new message" pulse.
        var st = (ScaleTransform)((TransformGroup)_row.RenderTransform).Children[0];
        var pulse = new DoubleAnimation(1.03, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase() };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    public void Rebuild()
    {
        _messages.Children.Clear();
        var shown = Items.TakeLast(4).ToList();
        if (Items.Count > shown.Count)
            _messages.Children.Add(new TextBlock { Text = $"+{Items.Count - shown.Count} earlier", Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA)), FontSize = 10.5, Margin = new Thickness(0, 0, 0, 2) });
        for (int i = 0; i < shown.Count; i++)
        {
            var el = NovaChatWindow.MessageText(shown[i], 13, maxLines: shown.Count == 1 ? 5 : 2, includeTitle: i == 0);
            if (i > 0) el.Margin = new Thickness(0, 4, 0, 0);
            _messages.Children.Add(el);
        }
        var latest = Items.Last();
        _meta.Text = Items.Count > 1 ? $"{Items.Count} new · {latest.At:HH:mm}" : latest.At.ToString("HH:mm");
    }

    public void ApplyShape(bool above, bool alignRight)
    {
        // The corner nearest Nova is tight, like a chat tail; the avatar sits on the side away from Nova.
        _card.CornerRadius = (above, alignRight) switch
        {
            (true, true) => new CornerRadius(16, 16, 4, 16),
            (true, false) => new CornerRadius(16, 16, 16, 4),
            (false, true) => new CornerRadius(16, 4, 16, 16),
            _ => new CornerRadius(4, 16, 16, 16),
        };
        Grid.SetColumn(_avatar, alignRight ? 0 : 2);
        Grid.SetColumn(_card, 1);
        _avatar.Margin = alignRight ? new Thickness(0, 0, 8, 2) : new Thickness(8, 0, 0, 2);
        _avatar.VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        _row.RenderTransformOrigin = new Point(alignRight ? 1 : 0, above ? 1 : 0);
    }

    public void Enter(bool above)
    {
        var group = (TransformGroup)_row.RenderTransform;
        var st = (ScaleTransform)group.Children[0];
        var tt = (TranslateTransform)group.Children[1];
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(above ? 16 : -16, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        _row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        Restart();
    }

    private void Restart()
    {
        // Long messages stay a little longer: 7 s plus reading time, up to 16 s.
        var chars = Items.TakeLast(4).Sum(n => n.Title.Length + n.Body.Length);
        _timer.Interval = TimeSpan.FromSeconds(Math.Clamp(7 + chars / 25.0, 7, 16));
        _timer.Stop();
        _timer.Start();
    }

    public void Pause() => _timer.Stop();

    public void Resume()
    {
        // After the mouse leaves, give a few seconds before it goes.
        _timer.Interval = TimeSpan.FromSeconds(4);
        _timer.Stop();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();
}

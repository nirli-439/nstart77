using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using RaycastPersonal.Services;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;

namespace RaycastPersonal.Windows;

/// <summary>Dark, rounded context menu used by Nova (matches the launcher's zinc/violet palette).</summary>
internal static class NovaMenu
{
    internal static readonly Color Background = Color.FromArgb(26, 26, 32);
    internal static readonly Color Border = Color.FromArgb(56, 56, 68);
    internal static readonly Color Hover = Color.FromArgb(58, 46, 92);
    internal static readonly Color Text = Color.FromArgb(228, 228, 231);
    internal static readonly Color TextMuted = Color.FromArgb(113, 113, 122);
    internal static readonly Color Accent = Color.FromArgb(139, 92, 246);

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    private static readonly NovaMenuRenderer SharedRenderer = new();

    public static ContextMenuStrip Create()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = SharedRenderer,
            BackColor = Background,
            ForeColor = Text,
            Font = new Font("Segoe UI", 9.5f),
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Padding = new Padding(2, 4, 2, 4),
            DropShadowEnabled = true,
        };
        menu.Opened += (_, _) => RoundCorners(menu);
        return menu;
    }

    public static ToolStripMenuItem Item(string text, Action onClick, bool enabled = true, bool isChecked = false)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled, Checked = isChecked, Padding = new Padding(0, 3, 0, 3) };
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>Styles a submenu's dropdown the same way as the root menu.</summary>
    public static void StyleDropDown(ToolStripMenuItem parent)
    {
        if (parent.DropDown is ToolStripDropDownMenu dd)
        {
            dd.Renderer = SharedRenderer;
            dd.BackColor = Background;
            dd.ForeColor = Text;
            dd.ShowImageMargin = false;
            dd.ShowCheckMargin = true;
            dd.Padding = new Padding(2, 4, 2, 4);
            dd.Opened += (_, _) => RoundCorners(dd);
        }
    }

    private static void RoundCorners(Control c)
    {
        try
        {
            int pref = DWMWCP_ROUND;
            Win32Native.DwmSetWindowAttribute(c.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch { }
    }

    private sealed class NovaColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientMiddle => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
        public override Color CheckBackground => Accent;
        public override Color CheckSelectedBackground => Accent;
        public override Color CheckPressedBackground => Accent;
    }

    private sealed class NovaMenuRenderer : ToolStripProfessionalRenderer
    {
        public NovaMenuRenderer() : base(new NovaColorTable()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Border);
            var r = e.AffectedBounds;
            e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using var path = RoundedRect(r, 5);
            using var brush = new SolidBrush(Hover);
            g.FillPath(brush, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? TextMuted : e.Item.Selected ? Color.White : Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item?.Enabled == false ? TextMuted : Color.FromArgb(161, 161, 170);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Border);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            int size = Math.Min(r.Width, r.Height);
            var box = new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
            box.Inflate(-1, -1);
            using (var path = RoundedRect(box, 4))
            using (var brush = new SolidBrush(Accent))
                g.FillPath(brush, path);
            using var pen = new Pen(Color.White, Math.Max(1.6f, size / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            float x = box.X, y = box.Y, w = box.Width, h = box.Height;
            g.DrawLines(pen, new[]
            {
                new PointF(x + w * 0.26f, y + h * 0.52f),
                new PointF(x + w * 0.43f, y + h * 0.68f),
                new PointF(x + w * 0.74f, y + h * 0.34f),
            });
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}

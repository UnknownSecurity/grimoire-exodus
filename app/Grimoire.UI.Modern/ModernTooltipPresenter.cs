using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Grimoire.UI.Modern
{
    // An owned, non-activating window can cover child HWNDs that HTML cannot cover.
    // It never hides, resizes, reparents or changes the native game control.
    internal sealed class ModernTooltipPresenter : IDisposable
    {
        private readonly Control host;
        private TooltipWindow window;
        private Form owner;

        public ModernTooltipPresenter(Control host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            host.VisibleChanged += Host_Changed;
        }

        public bool Show(ModernTooltipRequest tooltip)
        {
            Form currentOwner = host.FindForm();
            if (currentOwner == null || currentOwner.IsDisposed || !currentOwner.Visible || !host.Visible
                || currentOwner.WindowState == FormWindowState.Minimized || Form.ActiveForm != currentOwner)
            { Hide(); return false; }
            if (!ReferenceEquals(owner, currentOwner))
            {
                DetachOwner();
                owner = currentOwner;
                owner.Deactivate += Host_Changed;
                owner.LocationChanged += Host_Changed;
                owner.Resize += Host_Changed;
                owner.VisibleChanged += Host_Changed;
            }
            Rectangle bounds = ModernUiProtocol.MapViewport(tooltip.Bounds, host.ClientSize);
            if (bounds.Width < 16 || bounds.Height < 16) { Hide(); return false; }
            if (window == null || window.IsDisposed) window = new TooltipWindow();
            float scale = (float)(host.ClientSize.Width / tooltip.Bounds.ViewportWidth);
            window.SetContent(tooltip.Text, tooltip.Shortcut, Math.Max(9f, Math.Min(24f, (float)tooltip.FontSize * scale)));
            window.Bounds = new Rectangle(host.PointToScreen(bounds.Location), bounds.Size);
            if (!window.Visible) window.Show(owner);
            window.Invalidate();
            return true;
        }

        public void Hide() { if (window != null && !window.IsDisposed) window.Hide(); }
        private void Host_Changed(object sender, EventArgs e) { Hide(); }

        private void DetachOwner()
        {
            Hide();
            if (owner == null) return;
            owner.Deactivate -= Host_Changed;
            owner.LocationChanged -= Host_Changed;
            owner.Resize -= Host_Changed;
            owner.VisibleChanged -= Host_Changed;
            owner = null;
        }

        public void Dispose()
        {
            DetachOwner();
            host.VisibleChanged -= Host_Changed;
            window?.Dispose(); window = null;
        }

        private sealed class TooltipWindow : Form
        {
            private string text = string.Empty, shortcut = string.Empty;
            private Font textFont, shortcutFont;
            private float padding = 10;

            public TooltipWindow()
            {
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.FromArgb(24, 27, 32);
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams parameters = base.CreateParams;
                    parameters.ExStyle |= 0x00000080 | 0x08000000 | 0x00000020; // tool window, no activate, transparent input
                    parameters.ClassStyle |= 0x00020000; // native popup shadow
                    return parameters;
                }
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == 0x0084) { message.Result = new IntPtr(-1); return; } // HTTRANSPARENT
                if (message.Msg == 0x0021) { message.Result = new IntPtr(3); return; } // MA_NOACTIVATE
                base.WndProc(ref message);
            }

            public void SetContent(string label, string key, float fontSize)
            {
                text = label; shortcut = key;
                if (textFont != null && Math.Abs(textFont.Size - fontSize) < .01f) return;
                textFont?.Dispose(); shortcutFont?.Dispose();
                textFont = new Font("Segoe UI", fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
                shortcutFont = new Font("Segoe UI", Math.Max(8f, fontSize * .86f), FontStyle.Regular, GraphicsUnit.Pixel);
                padding = fontSize * .8f;
            }

            private GraphicsPath Shape(RectangleF rectangle)
            {
                float diameter = Math.Min(14f * (textFont?.Size ?? 12.5f) / 12.5f, Math.Min(rectangle.Width, rectangle.Height));
                var path = new GraphicsPath();
                path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
                path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
                path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                return path;
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
                using (GraphicsPath shape = Shape(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height)))
                {
                    Region previous = Region;
                    Region = new Region(shape);
                    previous?.Dispose();
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (textFont == null || ClientSize.Width < 2 || ClientSize.Height < 2) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath shape = Shape(new RectangleF(.5f, .5f, Width - 1, Height - 1)))
                using (var background = new SolidBrush(BackColor))
                using (var border = new Pen(Color.FromArgb(48, 52, 59)))
                { e.Graphics.FillPath(background, shape); e.Graphics.DrawPath(border, shape); }
                int inset = (int)Math.Round(padding);
                Rectangle label = new Rectangle(inset, 0, Math.Max(1, ClientSize.Width - inset * 2), ClientSize.Height);
                const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                if (shortcut.Length > 0)
                {
                    int keyWidth = Math.Min(label.Width / 2, TextRenderer.MeasureText(shortcut, shortcutFont).Width + 8);
                    var keyBounds = new Rectangle(ClientSize.Width - inset - keyWidth, 4, keyWidth, Math.Max(1, ClientSize.Height - 8));
                    using (var brush = new SolidBrush(Color.FromArgb(34, 38, 45))) e.Graphics.FillRectangle(brush, keyBounds);
                    TextRenderer.DrawText(e.Graphics, shortcut, shortcutFont, keyBounds, Color.FromArgb(166, 171, 180), flags | TextFormatFlags.HorizontalCenter);
                    label.Width = Math.Max(1, label.Width - keyWidth - 7);
                }
                TextRenderer.DrawText(e.Graphics, text, textFont, label, Color.FromArgb(244, 241, 251), flags);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { textFont?.Dispose(); shortcutFont?.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}

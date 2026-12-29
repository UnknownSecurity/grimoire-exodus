using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.Utils;

namespace Grimoire.UI.Modern
{
    // Preserve the HTML SwipeToast, but put it in an owned popup above native HWNDs.
    // A notification must never resize, hide or reparent the game surface.
    internal sealed class ModernToastPresenter : IDisposable
    {
        private const string Address = "https://grimoire.local/Shell/index.html?notifications";
        private readonly WebView2 host;
        private readonly Func<Form, bool> isOwnerActive;
        private Popup window;
        private WebView2 view;
        private Form owner;
        private Task initialization;
        private readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private JArray notices = new JArray();
        private ModernGameViewport bounds;
        private int revision, measuredHeight = 160;
        private bool disposed;
        private JArray cards = new JArray();
        private double layoutWidth;
        public event Action<string> Closed;

        internal ModernToastPresenter(WebView2 host) : this(host, form => Form.ActiveForm == form) { }

        // Keep desktop activation separate from rendering so native integration
        // tests can exercise both states without stealing foreground focus.
        internal ModernToastPresenter(WebView2 host, Func<Form, bool> isOwnerActive)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.isOwnerActive = isOwnerActive ?? throw new ArgumentNullException(nameof(isOwnerActive));
        }

        public async Task<bool> SyncAsync(JArray content, ModernGameViewport rectangle)
        {
            if (disposed) return false;
            int current = ++revision;
            notices = (JArray)content.DeepClone(); bounds = rectangle;
            if (notices.Count == 0) { Publish(); window?.Hide(); return true; }
            try
            {
                if (initialization == null) initialization = InitializeAsync();
                await initialization;
                if (disposed || current != revision) return true;
                Publish(); Position();
                return true;
            }
            catch { Clear(); return false; }
        }

        private async Task InitializeAsync()
        {
            owner = host.FindForm();
            if (owner == null || owner.IsDisposed || host.CoreWebView2 == null) throw new InvalidOperationException();
            window = new Popup { Width = 368, Height = measuredHeight, Region = new Region(Rectangle.Empty) };
            view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(24, 27, 32), TabStop = false };
            window.Controls.Add(view);
            IntPtr popupHandle = window.Handle;
            IntPtr browserHandle = view.Handle;
            await view.EnsureCoreWebView2Async(host.CoreWebView2.Environment);
            if (disposed) return;
            var core = view.CoreWebView2;
            var settings = core.Settings;
            settings.AreDefaultContextMenusEnabled = false; settings.AreDevToolsEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false; settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = false; settings.IsGeneralAutofillEnabled = false;
            settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping("grimoire.local", Path.Combine(AppPaths.ApplicationDirectory, "Resources"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (sender, e) => { if (!string.Equals(e.Uri, Address, StringComparison.Ordinal)) e.Cancel = true; };
            core.NewWindowRequested += (sender, e) => { e.Handled = true; };
            core.PermissionRequested += (sender, e) => { e.State = CoreWebView2PermissionState.Deny; };
            core.WebMessageReceived += Receive;
            core.Navigate(Address);
            owner.LocationChanged += Reposition; owner.Resize += Reposition; owner.Activated += Reposition;
            owner.Deactivate += Reposition; owner.VisibleChanged += Reposition;
            host.VisibleChanged += Reposition;
            Task completed = await Task.WhenAny(ready.Task, Task.Delay(8000));
            if (completed != ready.Task) throw new TimeoutException("Notification surface did not initialize.");
            await ready.Task;
        }

        private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (disposed || !string.Equals(e.Source, Address, StringComparison.Ordinal)) return;
            JObject message;
            try { if (e.WebMessageAsJson.Length > 1024) return; message = JObject.Parse(e.WebMessageAsJson); }
            catch { return; }
            string kind = message.Value<string>("kind");
            if (kind == "ready") { ready.TrySetResult(true); Publish(); return; }
            if (kind == "layout")
            {
                if (!ReadNumber(message, "height", 0, 4096, out double height)
                    || !ReadNumber(message, "viewportWidth", 1, 4096, out double width)
                    || !(message["cards"] is JArray shapes) || shapes.Count > 2) return;
                foreach (JToken shape in shapes)
                {
                    if (!(shape is JObject card)) return;
                    foreach (string field in new[] { "x", "y", "width", "height", "radius", "clipX", "clipY", "clipWidth", "clipHeight" })
                        if (!ReadNumber(card, field, field == "x" || field == "y" ? -4096 : 0, 4096, out _)) return;
                }
                measuredHeight = Math.Max(1, Math.Min(320, (int)Math.Ceiling(height)));
                cards = (JArray)shapes.DeepClone(); layoutWidth = width;
                Position();
            }
            else if (kind == "close")
            {
                string id = message.Value<string>("id");
                foreach (JObject notice in notices)
                    if (notice.Value<string>("id") == id) { Closed?.Invoke(id); break; }
            }
        }

        private static bool ReadNumber(JObject value, string name, double minimum, double maximum, out double number)
        {
            number = 0;
            JToken token = value[name];
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return false;
            return double.TryParse(token.ToString(Formatting.None), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out number) && !double.IsNaN(number)
                && !double.IsInfinity(number) && number >= minimum && number <= maximum;
        }

        private void ClipToCards()
        {
            if (layoutWidth <= 0) return;
            float scale = (float)(view.ClientSize.Width / layoutWidth);
            var region = new Region(); region.MakeEmpty();
            foreach (JObject card in cards)
            {
                float x = card.Value<float>("x") * scale, y = card.Value<float>("y") * scale;
                float width = card.Value<float>("width") * scale, height = card.Value<float>("height") * scale;
                if (width < 1 || height < 1) continue;
                float diameter = Math.Min(Math.Min(width, height), card.Value<float>("radius") * scale * 2);
                using (var path = new GraphicsPath())
                {
                    if (diameter < 1) path.AddRectangle(new RectangleF(x, y, width, height));
                    else
                    {
                        path.AddArc(x, y, diameter, diameter, 180, 90);
                        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
                        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
                        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
                        path.CloseFigure();
                    }
                    using (var visible = new Region(path))
                    {
                        visible.Intersect(new RectangleF(card.Value<float>("clipX") * scale, card.Value<float>("clipY") * scale,
                            card.Value<float>("clipWidth") * scale, card.Value<float>("clipHeight") * scale));
                        region.Union(visible);
                    }
                }
            }
            Region previous = window.Region; window.Region = region; previous?.Dispose();
        }

        private void Publish()
        {
            if (disposed || !ready.Task.IsCompleted || view?.CoreWebView2 == null) return;
            view.CoreWebView2.PostWebMessageAsJson(new JObject { ["kind"] = "notices", ["notices"] = notices }.ToString(Formatting.None));
        }

        private void Position()
        {
            if (disposed || window == null || owner == null || bounds == null || !ready.Task.IsCompleted) return;
            if (notices.Count == 0 || !host.Visible || !owner.Visible || owner.WindowState == FormWindowState.Minimized || !isOwnerActive(owner))
            { window.Hide(); return; }
            Rectangle mapped = ModernUiProtocol.MapViewport(bounds, host.ClientSize);
            float scale = (float)(host.ClientSize.Width / bounds.ViewportWidth);
            int height = Math.Min(Math.Max(1, host.ClientSize.Height - mapped.Top), Math.Max(1, (int)Math.Ceiling(measuredHeight * scale)));
            window.Bounds = new Rectangle(host.PointToScreen(mapped.Location), new Size(mapped.Width, height));
            ClipToCards();
            if (!window.Visible) window.Show(owner);
        }
        private void Reposition(object sender, EventArgs e) { Position(); }
        public void Clear() { revision++; notices = new JArray(); cards = new JArray(); Publish(); window?.Hide(); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; ready.TrySetCanceled();
            host.VisibleChanged -= Reposition;
            if (owner != null)
            {
                owner.LocationChanged -= Reposition; owner.Resize -= Reposition; owner.Activated -= Reposition;
                owner.Deactivate -= Reposition; owner.VisibleChanged -= Reposition;
            }
            if (view?.CoreWebView2 != null) view.CoreWebView2.WebMessageReceived -= Receive;
            window?.Dispose(); view = null; window = null;
        }
        private sealed class Popup : Form
        {
            internal Popup() { AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(24, 27, 32); }
            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080; return p; } }
            protected override void WndProc(ref Message m) { if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } base.WndProc(ref m); }
        }
    }
}

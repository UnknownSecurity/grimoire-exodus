using Grimoire.PluginSdk;
using Grimoire.UI;
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Tools.Plugins
{
    internal sealed class PluginUiService : IPluginUiService
    {
        private readonly Control root;
        private readonly bool test;
        private readonly CancellationToken lifetime;
        public PluginUiService(Control root, bool test, CancellationToken lifetime)
        { this.root = root; this.test = test; this.lifetime = lifetime; }

        public async Task<IPluginWindow> ShowAsync(string title, Func<Control> createContent, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(title) || title.Length > 128) throw new ArgumentException("Provide a title up to 128 characters.");
            if (createContent == null) throw new ArgumentNullException(nameof(createContent));
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, token))
            {
                linked.Token.ThrowIfCancellationRequested();
                if (test) throw new NotSupportedException("Native UI is unavailable in simulated tests.");
                if (root == null || root.IsDisposed || !root.IsHandleCreated) throw new InvalidOperationException("The application UI is unavailable.");
                var result = new TaskCompletionSource<IPluginWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (linked.Token.Register(() => result.TrySetCanceled()))
                {
                    Action show = () =>
                    {
                        GrimoireForm form = null;
                        try
                        {
                            if (result.Task.IsCompleted) return;
                            linked.Token.ThrowIfCancellationRequested();
                            if (root.IsDisposed || !root.IsHandleCreated) throw new InvalidOperationException("The application UI is unavailable.");
                            form = new GrimoireForm { Text = title, ClientSize = new Size(460, 320),
                                MinimumSize = new Size(360, 240), StartPosition = FormStartPosition.CenterParent,
                                ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi };
                            var content = createContent() ?? throw new InvalidOperationException("The UI factory returned no control.");
                            content.Dock = DockStyle.Fill; form.Controls.Add(content);
                            ApplyTheme(form, Root.LightMode);
                            var window = new Window(root, form, content, lifetime);
                            form.Show(root);
                            if (!result.TrySetResult(window)) form.Close();
                        }
                        catch (Exception exception) { form?.Dispose(); result.TrySetException(exception); }
                    };
                    if (root.InvokeRequired) root.BeginInvoke(show); else show();
                    return await result.Task.ConfigureAwait(false);
                }
            }
        }

        internal static void ApplyTheme(Control control, bool light)
        {
            Color background = light ? Color.FromArgb(245, 246, 248) : Color.FromArgb(28, 32, 40);
            Color input = light ? Color.White : Color.FromArgb(18, 21, 28);
            Color text = light ? Color.FromArgb(30, 34, 42) : Color.FromArgb(230, 232, 238);
            control.ForeColor = text;
            control.BackColor = control is TextBoxBase || control is UpDownBase || control is ComboBox
                || control is ListBox || control is ListView || control is TreeView ? input : background;
            if (control is Button button)
            {
                button.UseVisualStyleBackColor = false;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = light ? Color.FromArgb(184, 188, 200) : Color.FromArgb(76, 80, 96);
            }
            if (control is CheckBox checkbox) checkbox.UseVisualStyleBackColor = false;
            foreach (Control child in control.Controls) ApplyTheme(child, light);
        }

        private sealed class Window : IPluginWindow
        {
            private readonly Control root;
            private readonly Form form;
            private readonly Control content;
            private readonly CancellationToken lifetime;
            private CancellationTokenRegistration registration;
            private readonly TaskCompletionSource<bool> closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task Closed => closed.Task;
            public Window(Control root, Form form, Control content, CancellationToken lifetime)
            {
                this.root = root; this.form = form; this.content = content; this.lifetime = lifetime;
                Action finish = () => { if (closed.TrySetResult(true)) registration.Dispose(); };
                form.FormClosed += (sender, args) => finish();
                form.Disposed += (sender, args) => finish();
                form.Activated += (sender, args) => ApplyTheme(form, Root.LightMode);
                registration = lifetime.Register(() =>
                {
                    if (!root.IsDisposed && root.IsHandleCreated)
                    {
                        try { root.BeginInvoke(new Action(() => { if (!form.IsDisposed) form.Close(); })); }
                        catch (InvalidOperationException) { }
                    }
                });
            }
            public Task UpdateAsync(Action<Control> update, CancellationToken token)
            {
                if (update == null) throw new ArgumentNullException(nameof(update));
                return InvokeAsync(() => { update(content); if (!form.IsDisposed) ApplyTheme(form, Root.LightMode); }, token, false);
            }
            public Task CloseAsync() => InvokeAsync(form.Close, CancellationToken.None, true);
            private async Task InvokeAsync(Action action, CancellationToken token, bool closing)
            {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(closing ? CancellationToken.None : lifetime, token))
                {
                    linked.Token.ThrowIfCancellationRequested();
                    if (closed.Task.IsCompleted || root.IsDisposed) return;
                    var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using (linked.Token.Register(() => result.TrySetCanceled()))
                    {
                        Action invoke = () =>
                        {
                            try
                            {
                                if (result.Task.IsCompleted) return;
                                if (!form.IsDisposed) action();
                                result.TrySetResult(true);
                            }
                            catch (Exception exception) { result.TrySetException(exception); }
                        };
                        if (root.InvokeRequired) root.BeginInvoke(invoke); else invoke();
                        await result.Task.ConfigureAwait(false);
                    }
                }
            }
        }
    }
}

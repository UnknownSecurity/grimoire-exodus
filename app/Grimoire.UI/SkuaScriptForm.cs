using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Grimoire.SkuaIntegration;
using Skua.Core.Interfaces;
using Skua.Core.Options;
using Skua.Core.Scripts;

namespace Grimoire.UI
{
    /// <summary>
    /// Grimoire icindeki Skua betik calistirici pencere:
    /// betik sec -> meta + optionlari betigi CALISTIRMADAN oku -> kendi option arayuzu ->
    /// Roslyn ile derle ve ScriptMain(bot) cagir -> log + durdurma.
    /// </summary>
    public sealed class SkuaScriptForm : Form
    {
        private readonly SkuaScriptHost _host = new SkuaScriptHost();
        private readonly Dictionary<IOption, Control> _editors = new Dictionary<IOption, Control>();

        private TextBox _txtScript;
        private Button _btnBrowse;
        private Button _btnSave;
        private Button _btnRun;
        private Button _btnStop;
        private Label _lblMeta;
        private FlowLayoutPanel _pnlOptions;
        private TextBox _txtLog;
        private Label _lblStatus;

        public SkuaScriptForm()
        {
            BuildLayout();
            _host.LogReceived += OnScriptLog;
            _host.RunningChanged += OnRunningChanged;
            _btnRun.Enabled = false;
            _btnStop.Enabled = false;
            _lblStatus.Text = "Hazir. Bir Skua betigi secin.";
        }

        public SkuaScriptHost Host
        {
            get { return _host; }
        }

        private void BuildLayout()
        {
            Text = "Skua Script Runner";
            Width = 900;
            Height = 680;
            MinimumSize = new Size(720, 520);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(28, 32, 40);
            ForeColor = Color.Gainsboro;

            Label lblScript = new Label
            {
                Text = "Betik:",
                Left = 12,
                Top = 16,
                Width = 52,
                ForeColor = Color.Gainsboro
            };
            _txtScript = new TextBox
            {
                Left = 68,
                Top = 12,
                Width = 640,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ReadOnly = true,
                BackColor = Color.FromArgb(40, 44, 52),
                ForeColor = Color.Gainsboro
            };
            _btnBrowse = new Button
            {
                Text = "Gozat...",
                Left = 716,
                Top = 10,
                Width = 150,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = Color.FromArgb(52, 57, 66),
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            _btnBrowse.Click += delegate { BrowseScript(); };

            _lblMeta = new Label
            {
                Left = 12,
                Top = 46,
                Width = 854,
                Height = 54,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.FromArgb(36, 40, 48),
                ForeColor = Color.Gainsboro,
                Padding = new Padding(6),
                Text = "Meta bilgisi betik secilince burada gorunur."
            };

            Label lblOptions = new Label
            {
                Text = "Secenekler:",
                Left = 12,
                Top = 108,
                Width = 200,
                ForeColor = Color.Gainsboro
            };

            _pnlOptions = new FlowLayoutPanel
            {
                Left = 12,
                Top = 130,
                Width = 854,
                Height = 190,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.FromArgb(36, 40, 48),
                Padding = new Padding(6)
            };

            _btnSave = new Button
            {
                Text = "Kaydet",
                Left = 12,
                Top = 328,
                Width = 100,
                BackColor = Color.FromArgb(52, 57, 66),
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            _btnSave.Click += delegate { SaveOptionsFromUi(); };

            _btnRun = new Button
            {
                Text = "Calistir",
                Left = 120,
                Top = 328,
                Width = 110,
                BackColor = Color.FromArgb(52, 57, 66),
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            _btnRun.Click += async delegate { await RunFromUi(); };

            _btnStop = new Button
            {
                Text = "Durdur",
                Left = 238,
                Top = 328,
                Width = 110,
                BackColor = Color.FromArgb(52, 57, 66),
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            _btnStop.Click += delegate
            {
                _host.Stop();
                _lblStatus.Text = "Durduruluyor...";
            };

            _lblStatus = new Label
            {
                Left = 360,
                Top = 334,
                Width = 506,
                Height = 20,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = Color.Gainsboro,
                AutoEllipsis = true,
                Text = "Hazir."
            };

            Label lblLog = new Label
            {
                Text = "Gunluk:",
                Left = 12,
                Top = 360,
                Width = 200,
                ForeColor = Color.Gainsboro
            };

            _txtLog = new TextBox
            {
                Left = 12,
                Top = 382,
                Width = 854,
                Height = 240,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(20, 23, 28),
                ForeColor = Color.Gainsboro,
                Font = new Font(FontFamily.GenericMonospace, 9f)
            };

            Controls.Add(lblScript);
            Controls.Add(_txtScript);
            Controls.Add(_btnBrowse);
            Controls.Add(_lblMeta);
            Controls.Add(lblOptions);
            Controls.Add(_pnlOptions);
            Controls.Add(_btnSave);
            Controls.Add(_btnRun);
            Controls.Add(_btnStop);
            Controls.Add(_lblStatus);
            Controls.Add(lblLog);
            Controls.Add(_txtLog);
        }

        private void BrowseScript()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Skua betigi sec";
                dialog.Filter = "Skua betigi (*.cs)|*.cs|Tum dosyalar (*.*)|*.*";
                if (!string.IsNullOrEmpty(_txtScript.Text))
                    dialog.InitialDirectory = System.IO.Path.GetDirectoryName(_txtScript.Text);
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                LoadScript(dialog.FileName);
            }
        }

        private void LoadScript(string path)
        {
            try
            {
                ScriptLoadResult result = _host.Prepare(path);
                _txtScript.Text = path;
                _lblMeta.Text = FormatMetadata(result);
                BuildOptionEditors();
                _txtLog.Clear();
                _btnRun.Enabled = true;
                _lblStatus.Text = "Betik yuklendi (calistirilmadi). Secenekleri duzenleyip Calistir'a basin.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Skua betigi yuklenemedi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _lblStatus.Text = "Yukleme hatasi: " + ex.Message;
            }
        }

        private static string FormatMetadata(ScriptLoadResult result)
        {
            ScriptMetadata meta = result.Metadata ?? new ScriptMetadata();
            string name = string.IsNullOrEmpty(meta.Name) ? "(adsiz)" : meta.Name;
            string description = string.IsNullOrEmpty(meta.Description) ? "-" : meta.Description;
            string tags = meta.Tags == null || meta.Tags.Count == 0 ? "-" : string.Join(", ", meta.Tags);
            string unsupported = result.Unsupported == null || result.Unsupported.Count == 0
                ? string.Empty
                : Environment.NewLine + "Desteklenmeyen option bildirimi: " + result.Unsupported.Count;
            return "Ad: " + name + Environment.NewLine +
                   "Aciklama: " + description + Environment.NewLine +
                   "Etiketler: " + tags + unsupported;
        }

        private void BuildOptionEditors()
        {
            _pnlOptions.SuspendLayout();
            _pnlOptions.Controls.Clear();
            _editors.Clear();

            List<IOption> options = _host.Config.Options;
            if (options.Count == 0)
            {
                _pnlOptions.Controls.Add(new Label
                {
                    Text = "Bu betikte Option alani yok.",
                    AutoSize = true,
                    ForeColor = Color.Gray
                });
            }

            foreach (IOption option in options)
            {
                Panel row = new Panel { Width = 820, Height = 28 };
                Label label = new Label
                {
                    Text = string.IsNullOrEmpty(option.DisplayName) ? option.Name : option.DisplayName,
                    Left = 0,
                    Top = 5,
                    Width = 260,
                    ForeColor = Color.Gainsboro,
                    AutoEllipsis = true
                };
                ToolTip tip = new ToolTip();
                tip.SetToolTip(label, option.Description ?? string.Empty);

                object current = _host.GetOptionValue(option);
                Control editor;
                if (option.Type == typeof(bool))
                {
                    editor = new CheckBox
                    {
                        Left = 268,
                        Top = 4,
                        Width = 60,
                        Checked = current is bool && (bool)current,
                        BackColor = Color.Transparent,
                        ForeColor = Color.Gainsboro
                    };
                }
                else
                {
                    editor = new TextBox
                    {
                        Left = 268,
                        Top = 3,
                        Width = 420,
                        Text = current == null ? string.Empty : Convert.ToString(current, CultureInfo.InvariantCulture),
                        BackColor = Color.FromArgb(40, 44, 52),
                        ForeColor = Color.Gainsboro
                    };
                }

                row.Controls.Add(label);
                row.Controls.Add(editor);
                _pnlOptions.Controls.Add(row);
                _editors[option] = editor;
            }

            _pnlOptions.ResumeLayout();
        }

        private bool ReadEditorsIntoConfig()
        {
            foreach (KeyValuePair<IOption, Control> pair in _editors)
            {
                IOption option = pair.Key;
                Control editor = pair.Value;
                CheckBox checkBox = editor as CheckBox;
                if (checkBox != null)
                {
                    _host.SetOptionValue(option, checkBox.Checked);
                    continue;
                }

                TextBox textBox = editor as TextBox;
                string text = textBox == null ? string.Empty : textBox.Text;
                Type target = Nullable.GetUnderlyingType(option.Type) ?? option.Type;
                try
                {
                    if (target == typeof(string))
                        _host.SetOptionValue(option, text);
                    else if (target == typeof(bool))
                        _host.SetOptionValue(option, bool.Parse(text.Trim()));
                    else
                        _host.SetOptionValue(option, Convert.ChangeType(text.Trim(), target, CultureInfo.InvariantCulture));
                }
                catch (Exception)
                {
                    MessageBox.Show(this, "Gecersiz deger: " + option.Name + " (" + option.Type.Name + ")",
                        "Skua secenegi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }

            return true;
        }

        private void SaveOptionsFromUi()
        {
            if (string.IsNullOrEmpty(_host.ScriptPath))
                return;

            if (!ReadEditorsIntoConfig())
                return;

            try
            {
                _host.SaveOptions();
                _lblStatus.Text = "Secenekler kaydedildi.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Kaydetme hatasi: " + ex.Message;
            }
        }

        private async System.Threading.Tasks.Task RunFromUi()
        {
            if (_host.IsRunning || string.IsNullOrEmpty(_host.ScriptPath))
                return;

            if (!ReadEditorsIntoConfig())
                return;

            try
            {
                _host.SaveOptions();
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Kaydetme hatasi: " + ex.Message;
                return;
            }

            _lblStatus.Text = "Betik derleniyor ve calistiriliyor...";
            bool ok = await _host.RunAsync();
            if (ok)
            {
                _lblStatus.Text = "Betik tamamlandi.";
            }
            else if (!string.IsNullOrEmpty(_host.LastError))
            {
                _lblStatus.Text = "Hata: " + _host.LastError;
                MessageBox.Show(this, _host.LastError, "Skua betigi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnScriptLog(string line)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string>(OnScriptLog), line);
                }
                catch (InvalidOperationException)
                {
                }
                return;
            }

            _txtLog.AppendText((line ?? string.Empty) + Environment.NewLine);
        }

        private void OnRunningChanged(bool running)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<bool>(OnRunningChanged), running);
                }
                catch (InvalidOperationException)
                {
                }
                return;
            }

            _btnRun.Enabled = !running && !string.IsNullOrEmpty(_host.ScriptPath);
            _btnStop.Enabled = running;
            _btnBrowse.Enabled = !running;
            _btnSave.Enabled = !running;
            if (running)
                _lblStatus.Text = "Calisiyor...";
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_host.IsRunning)
                _host.Stop();
            _host.LogReceived -= OnScriptLog;
            _host.RunningChanged -= OnRunningChanged;
            if (IScriptInterface.LogSink != null)
                IScriptInterface.LogSink = null;
            base.OnFormClosing(e);
        }
    }
}

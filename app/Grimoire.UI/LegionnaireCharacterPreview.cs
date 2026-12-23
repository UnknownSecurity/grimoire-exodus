using AxShockwaveFlashObjects;
using Grimoire.UI.Modern;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;

namespace Grimoire.UI
{
    internal sealed class LegionnaireCharacterPreview : IDisposable
    {
        internal const string MovieUrl = "https://game.aq.com/game/gamefiles/etc/chardetail/characterB.swf?v=2";
        private const string AssetBase = "https://game.aq.com/game/gamefiles/";
        private static readonly HttpClient client = CreateClient();
        private static HttpClient CreateClient()
        {
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate }) { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Grimoire-Exodus-Legionnaire/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            return http;
        }
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        internal readonly Panel Host = new Panel { BackColor = Color.FromArgb(20, 22, 28), Visible = false };
        internal readonly string AccountId;
        internal string Status = "LOADING";
        internal string FailureKind, FailureStage = "FETCH";
        internal int FailureHttpStatus;
        internal Rectangle Bounds;
        internal Rectangle ContentBounds;
        private AxShockwaveFlash flash;
        private bool disposed, nativeStarted;
        private string pendingFlashVars;
        private System.Windows.Forms.Timer loadTimer;
        internal bool IsPrepared => pendingFlashVars != null || flash != null;
        private readonly Action changed;

        internal LegionnaireCharacterPreview(string accountId, Action changed)
        {
            AccountId = accountId; this.changed = changed;
            Host.Resize += delegate { LayoutCharacter(); };
            Host.VisibleChanged += delegate { if (Host.Visible) StartNativeMovie(); };
        }

        internal void LayoutCharacter()
        {
            if (flash == null || Host.ClientSize.Height < 1) return;
            Rectangle content = ContentBounds.IsEmpty ? new Rectangle(Point.Empty, Host.ClientSize) : ContentBounds;
            // The official 715x455 scene places its avatar to the right of the stats.
            // Cover every viewport edge while centring the avatar region. Keep the
            // movie's aspect ratio so wide cards do not acquire empty side bands.
            double scale = Math.Max(content.Height / 455d, content.Width / (715d * .8));
            int width = (int)Math.Ceiling(715 * scale), height = (int)Math.Ceiling(455 * scale);
            var bounds = new Rectangle(content.X + (content.Width - width) / 2 - (int)(width * .1),
                content.Y + (content.Height - height) / 2, width, height);
            if (flash.Bounds != bounds) flash.Bounds = bounds;
        }

        internal static string ParseFlashVars(string html)
        {
            if (string.IsNullOrWhiteSpace(html) || html.Length > 524288) throw new InvalidDataException();
            Match match = Regex.Match(html, "<param\\b[^>]*\\bname=[\"']FlashVars[\"'][^>]*\\bvalue=[\"'](?<value>[^\"']*)[\"']", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(150));
            if (!match.Success) throw new InvalidDataException();
            string vars = WebUtility.HtmlDecode(match.Groups["value"].Value);
            if (vars.Length > 32768) throw new InvalidDataException();
            var values = HttpUtility.ParseQueryString(vars);
            if (string.IsNullOrWhiteSpace(values["strName"])) throw new InvalidDataException();
            foreach (string key in values.AllKeys)
            {
                if (key == null || key.IndexOf("File", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string value = values[key];
                if (string.IsNullOrWhiteSpace(value) || value == "none") continue;
                if (value.Contains(":") || value.Contains("..") || value.Contains("\\") || value.StartsWith("/") || value.Contains("?") || value.Contains("#")) throw new InvalidDataException();
            }
            return vars;
        }

        internal async Task LoadAsync(string character)
        {
            try
            {
                cancellation.CancelAfter(TimeSpan.FromSeconds(20));
                string vars;
                using (var response = await client.GetAsync("https://account.aq.com/CharPage?id=" + Uri.EscapeDataString(character), HttpCompletionOption.ResponseHeadersRead, cancellation.Token))
                {
                    if (!response.IsSuccessStatusCode) FailureHttpStatus = (int)response.StatusCode;
                    response.EnsureSuccessStatusCode();
                    using (Stream stream = await response.Content.ReadAsStreamAsync())
                    using (var content = new MemoryStream())
                    {
                        byte[] buffer = new byte[8192]; int count;
                        while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, cancellation.Token)) > 0)
                        {
                            if (content.Length + count > 524288) throw new InvalidDataException();
                            content.Write(buffer, 0, count);
                        }
                        FailureStage = "PARSE";
                        vars = ParseFlashVars(System.Text.Encoding.UTF8.GetString(content.ToArray()));
                    }
                }
                if (disposed || cancellation.IsCancellationRequested) return;
                FailureStage = "FLASH";
                pendingFlashVars = vars;
                // The shell can keep the native host hidden while the picker is open.
                // Initialize ActiveX only after the host is visible, with live bounds.
                changed();
                StartNativeMovie();
            }
            catch (OperationCanceledException) { if (!disposed) Status = "UNAVAILABLE"; }
            catch (Exception exception) { if (!disposed) { FailureKind = exception.GetBaseException().GetType().Name; Status = "UNAVAILABLE"; flash?.Dispose(); flash = null; } }
            if (!disposed) changed();
        }

        private void StartNativeMovie()
        {
            if (disposed || nativeStarted || pendingFlashVars == null || !Host.Visible) return;
            nativeStarted = true;
            try
            {
                Host.CreateControl();
                flash = new AxShockwaveFlash(); flash.BeginInit();
                flash.Dock = DockStyle.None; Host.Controls.Add(flash); flash.EndInit();
                LayoutCharacter();
                flash.CreateControl();
                // Activate the control before assigning its movie.
                IntPtr handle = flash.Handle;
                // The official viewer registers ExternalInterface callbacks during startup.
                // This isolated control has no game/native action dispatcher.
                flash.FlashCall += delegate { flash.SetReturnValue("<null/>"); };
                flash.AllowScriptAccess = "always"; flash.AllowNetworking = "all";
                flash.Menu = false; flash.ScaleMode = 0; flash.BackgroundColor = 0x14161c;
                flash.Base = AssetBase; flash.FlashVars = pendingFlashVars;
                flash.Movie = MovieUrl + "&" + HttpUtility.ParseQueryString(pendingFlashVars).ToString();
                var started = DateTime.UtcNow;
                loadTimer = new System.Windows.Forms.Timer { Interval = 250 };
                loadTimer.Tick += delegate
                {
                    try
                    {
                        if (flash.PercentLoaded() >= 100) { Status = "READY"; loadTimer.Stop(); changed(); }
                        else if (DateTime.UtcNow - started > TimeSpan.FromSeconds(30)) { Status = "UNAVAILABLE"; loadTimer.Stop(); changed(); }
                    }
                    catch { Status = "UNAVAILABLE"; loadTimer.Stop(); changed(); }
                };
                loadTimer.Start();
                flash.Play();
                pendingFlashVars = null;
            }
            catch (Exception exception)
            {
                FailureKind = exception.GetBaseException().GetType().Name;
                Status = "UNAVAILABLE";
                loadTimer?.Stop();
                flash?.Dispose(); flash = null;
            }
            if (!disposed) changed();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true; cancellation.Cancel(); loadTimer?.Dispose(); flash?.Dispose(); Host.Dispose(); cancellation.Dispose();
        }
    }

    public partial class Root
    {
        private readonly LegionnaireCharacterPreview[] legionnairePreviews = new LegionnaireCharacterPreview[4];
        private readonly Rectangle[] legionnairePreviewBounds = new Rectangle[4];

        private void DisposeLegionnairePreview(int index)
        {
            var preview = legionnairePreviews[index];
            legionnairePreviews[index] = null;
            if (preview != null) { GamePanel.Controls.Remove(preview.Host); preview.Dispose(); }
        }

        private JToken UpdateLegionnairePreviews(JObject parameters)
        {
            var views = parameters["viewports"] as JArray;
            if (views == null || views.Count > 4) throw new ArgumentException("Choose up to four character viewports.");
            var bounds = new Dictionary<int, Rectangle>();
            var contentBounds = new Dictionary<int, Rectangle>();
            var accountIds = new Dictionary<int, string>();
            IReadOnlyList<Grimoire.Tools.AccountSummary> savedAccounts = null;
            int refresh = parameters.Value<int?>("refresh") ?? -1;
            foreach (JToken token in views)
            {
                JObject view = token as JObject;
                if (view == null) throw new ArgumentException("The character viewport is invalid.");
                int index = view.Value<int?>("index") ?? -1;
                ModernGameViewport viewport;
                if (index < 0 || index > 3 || bounds.ContainsKey(index) || !ModernUiProtocol.TryParseViewport(view, out viewport))
                    throw new ArgumentException("The character viewport is invalid.");
                string accountId = view.Value<string>("accountId") ?? legionnaireSlots[index]?.AccountId;
                if (string.IsNullOrEmpty(accountId) || accountIds.Values.Contains(accountId))
                    throw new ModernUiActionException("ACCOUNTS_INVALID_PREVIEW", "Choose a saved account for each character preview.");
                // Moving existing controls never rereads the vault or portrait files.
                if (legionnairePreviews[index]?.AccountId != accountId || refresh == index)
                {
                    if (savedAccounts == null) savedAccounts = Grimoire.Tools.AccountVault.GetAccounts();
                    if (!savedAccounts.Any(item => item.Id == accountId))
                        throw new ModernUiActionException("ACCOUNTS_INVALID_PREVIEW", "Choose a saved account for each character preview.");
                }
                accountIds.Add(index, accountId);
                bounds.Add(index, ModernUiProtocol.MapViewport(viewport, modernShellHost.ClientSize));
                contentBounds.Add(index, ParsePreviewContent(view, viewport, modernShellHost.ClientSize));
            }
            if (refresh >= 0 && refresh < 4) DisposeLegionnairePreview(refresh);
            bool dispose = parameters.Value<bool?>("dispose") == true;
            for (int i = 0; i < 4; i++)
            {
                Rectangle rect;
                legionnairePreviewBounds[i] = bounds.TryGetValue(i, out rect) ? rect : Rectangle.Empty;
                if (dispose || (modernWorkspace != "legionnaire" && modernWorkspace != "accounts")) { DisposeLegionnairePreview(i); continue; }
                if (legionnairePreviewBounds[i].IsEmpty) continue; // Keep loaded movies while off-screen.
                string accountId = accountIds[i];
                if (legionnairePreviews[i] != null && legionnairePreviews[i].AccountId != accountId) DisposeLegionnairePreview(i);
                if (legionnairePreviews[i] == null)
                {
                    var account = savedAccounts.First(item => item.Id == accountId);
                    var preview = new LegionnaireCharacterPreview(account.Id, delegate { ApplyModernWorkspaceZOrder(); modernShellHost?.RequestStatePublication(); });
                    legionnairePreviews[i] = preview; GamePanel.Controls.Add(preview.Host);
                    // The task handles failures itself and is cancelled with its control's lifetime.
                    _ = preview.LoadAsync(string.IsNullOrWhiteSpace(account.CharacterName) ? account.Username : account.CharacterName);
                }
                legionnairePreviews[i].ContentBounds = contentBounds[i];
            }
            ApplyModernWorkspaceZOrder();
            return Accepted();
        }

        private static Rectangle ParsePreviewContent(JObject view, ModernGameViewport viewport, Size hostSize)
        {
            if (view["contentWidth"] == null) return Rectangle.Empty;
            double x = view.Value<double>("contentX"), y = view.Value<double>("contentY"),
                width = view.Value<double>("contentWidth"), height = view.Value<double>("contentHeight");
            if (new[] { x, y, width, height }.Any(value => double.IsNaN(value) || double.IsInfinity(value))
                || x > 0 || y > 0 || x < -8192 || y < -8192 || width < 1 || height < 1 || width > 8192 || height > 8192
                || x + width < viewport.Width - 1 || y + height < viewport.Height - 1)
                throw new ArgumentException("The character content bounds are invalid.");
            double sx = hostSize.Width / viewport.ViewportWidth, sy = hostSize.Height / viewport.ViewportHeight;
            return new Rectangle((int)Math.Round(x * sx), (int)Math.Round(y * sy),
                Math.Max(1, (int)Math.Round(width * sx)), Math.Max(1, (int)Math.Round(height * sy)));
        }

        private void LayoutLegionnairePreviews()
        {
            for (int i = 0; i < 4; i++)
            {
                var preview = legionnairePreviews[i]; if (preview == null) continue;
                preview.Bounds = legionnairePreviewBounds[i];
                if (preview.Host.Bounds != preview.Bounds) preview.Host.Bounds = preview.Bounds;
                preview.LayoutCharacter();
                bool visible = modernShellActive && (modernWorkspace == "legionnaire" || modernWorkspace == "accounts") && !preview.Bounds.IsEmpty
                    && WindowState != FormWindowState.Minimized && preview.IsPrepared && preview.Status != "UNAVAILABLE";
                if (preview.Host.Visible != visible) preview.Host.Visible = visible;
            }
        }
    }
}

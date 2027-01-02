using Grimoire.Clients;
using Grimoire.Botting;
using Grimoire.Game;
using Grimoire.UI.Modern;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private const int ModernResizeBorderWidth = 6;
        private const int ModernMinimumWidthLogicalPixels = 960;
        private const int ModernMinimumHeightLogicalPixels = 620;
        private const int DwmNcRenderingPolicy = 2;
        private const int DwmNcRenderingEnabled = 2;
        private const int WmNcCalcSize = 0x0083;
        private const int WmNcHitTest = 0x0084;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpFrameChanged = 0x0020;
        private const int HtClient = 1;
        private const int HtLeft = 10;
        private const int HtRight = 11;
        private const int HtTop = 12;
        private const int HtTopLeft = 13;
        private const int HtTopRight = 14;
        private const int HtBottom = 15;
        private const int HtBottomLeft = 16;
        private const int HtBottomRight = 17;
        private const int ModernMaximizeEdgeCompensationLogicalPixels = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeNcCalcSizeParams
        {
            public NativeRect ProposedClient;
            public NativeRect PreviousWindow;
            public NativeRect PreviousClient;
            public IntPtr WindowPosition;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeDwmMargins
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("dwmapi.dll", CallingConvention = CallingConvention.Winapi, PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(
            IntPtr windowHandle,
            int attribute,
            ref int attributeValue,
            int attributeSize);

        [DllImport("dwmapi.dll", CallingConvention = CallingConvention.Winapi, PreserveSig = true)]
        private static extern int DwmExtendFrameIntoClientArea(
            IntPtr windowHandle,
            ref NativeDwmMargins margins);

        [DllImport("user32.dll", CallingConvention = CallingConvention.Winapi, SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr windowHandle,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        private bool modernShellRequested;
        private bool modernShellActive;
        private bool modernShellInitializationAttempted;
        private bool modernWindowFramePrepared;
        private bool modernStartupPresentationPending;
        private bool legacyHeaderWasVisible;
        private bool legacyMetricsWereVisible;
        private bool legacyClientStripWasVisible;
        private FormWindowState lastObservedWindowState = FormWindowState.Normal;
        private double legacyWindowOpacity = 1d;
        private Rectangle modernGameViewportBounds = Rectangle.Empty;
        private Rectangle legacyGamePanelBounds;
        private Size legacyMinimumSize;
        private Padding legacyRootPadding;
        private DockStyle legacyGamePanelDock;
        private FormBorderStyle legacyFormBorderStyle;
        private ModernShellHost modernShellHost;
        private long modernControlHoldStarted;
        private bool modernBotManagerV2Unlocked;
        private readonly Dictionary<Guid, Dictionary<string, List<string>>> modernPadChoices =
            new Dictionary<Guid, Dictionary<string, List<string>>>();

        internal bool IsModernShellActive => modernShellActive;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyModernWindowShadow();
        }

        private void InitializeModernShellFeature()
        {
            modernShellRequested = ModernShellFeature.IsEnabledForCurrentProcess();
            if (modernShellRequested)
            {
                legacyWindowOpacity = Opacity;
                modernStartupPresentationPending = true;
                Opacity = 0d;
                PrepareModernWindowFrame();
            }
        }

        private async Task TryInitializeModernShellAsync()
        {
            if (!modernShellRequested
                || modernShellActive
                || modernShellHost != null
                || modernShellInitializationAttempted
                || IsDisposed)
                return;
            modernShellInitializationAttempted = true;

            ModernShellHost host = new ModernShellHost(new RootModernUiApplication(this));
            host.Visible = true;
            host.GameViewportChanged += ModernShellHost_GameViewportChanged;
            host.ShellFailed += ModernShellHost_ShellFailed;
            modernShellHost = host;
            GamePanel.Controls.Add(host);
            host.SendToBack();

            try
            {
                await host.InitializeAsync();
                if (IsDisposed || Disposing || !ReferenceEquals(modernShellHost, host))
                    return;
                ActivateModernShell();
            }
            catch (Exception exception)
            {
                if (IsDisposed || Disposing || host.IsDisposed)
                    return;

                StartupDiagnostics.RecordException("Modern UI startup", exception, false);
                FallbackToLegacyShell(host);
            }
        }

        private void ActivateModernShell()
        {
            legacyHeaderWasVisible = panel1.Visible;
            legacyMetricsWereVisible = metricsPanel.Visible;
            legacyClientStripWasVisible = clientStripPanel != null && clientStripPanel.Visible;
            modernShellActive = true;
            panel1.Visible = false;
            metricsPanel.Visible = false;
            if (clientStripPanel != null)
                clientStripPanel.Visible = false;
            homeBrowser.Visible = false;
            modernShellHost.Visible = true;
            ApplyModernWindowFrameLayout();
            LayoutClientWorkspace();
            UpdateClientSurfaceVisibility();
            RestoreWorkspaceZOrder();
            modernShellHost.RequestStatePublication();
            CompleteModernStartupPresentation();
        }

        private void ModernShellHost_GameViewportChanged(ModernGameViewport viewport)
        {
            if (modernShellHost == null)
                return;

            Rectangle nextBounds = ModernUiProtocol.MapViewport(viewport, modernShellHost.ClientSize);
            if (!ModernUiProtocol.ShouldApplyViewport(modernGameViewportBounds, nextBounds))
                return;

            modernGameViewportBounds = nextBounds;
            if (!modernShellActive)
                return;
            ApplyModernClientSurfaceLayout();
            RestoreWorkspaceZOrder();
        }

        private void ModernShellHost_ShellFailed(Exception exception)
        {
            StartupDiagnostics.RecordException("Modern UI runtime", exception, false);
            FallbackToLegacyShell(modernShellHost);
        }

        private void FallbackToLegacyShell(ModernShellHost failedHost)
        {
            footerOverlayBounds = Rectangle.Empty;
            if (clientWorkspaces != null)
                foreach (var workspace in clientWorkspaces.Values) ApplyFooterClip(workspace.Host);
            if (failedHost != null)
            {
                failedHost.GameViewportChanged -= ModernShellHost_GameViewportChanged;
                failedHost.ShellFailed -= ModernShellHost_ShellFailed;
                GamePanel.Controls.Remove(failedHost);
                failedHost.Dispose();
            }
            if (ReferenceEquals(modernShellHost, failedHost))
                modernShellHost = null;

            bool wasActive = modernShellActive;
            modernShellActive = false;
            for (int i = 0; i < 4; i++) DisposeLegionnairePreview(i);
            modernGameViewportBounds = Rectangle.Empty;
            RestoreLegacyWindowFrame();
            if (wasActive)
            {
                panel1.Visible = legacyHeaderWasVisible;
                metricsPanel.Visible = legacyMetricsWereVisible;
                if (clientStripPanel != null)
                    clientStripPanel.Visible = legacyClientStripWasVisible;
            }
            foreach (ClientWorkspaceState workspace in clientWorkspaces.Values)
            {
                workspace.Host.Dock = DockStyle.Fill;
                workspace.Host.Bounds = GamePanel.ClientRectangle;
            }
            LayoutClientWorkspace();
            UpdateClientSurfaceVisibility();
            RestoreWorkspaceZOrder();
            CompleteModernStartupPresentation();
            if (startupComplete && primarySession == null && !IsDisposed && !Disposing)
                InitializeStartupClient(new List<string>());
        }

        private void CompleteModernStartupPresentation()
        {
            if (!modernStartupPresentationPending || IsDisposed || Disposing)
                return;

            modernStartupPresentationPending = false;
            Opacity = legacyWindowOpacity;
        }

        private void ApplyModernClientSurfaceLayout(bool forceNativeLayout = false)
        {
            if (!modernShellActive)
                return;

            Rectangle bounds = modernGameViewportBounds;
            foreach (ClientWorkspaceState workspace in clientWorkspaces.Values)
            {
                RuffleFlashBridge ruffleBridge = workspace.Session.FlashBridge as RuffleFlashBridge;
                if (ruffleBridge?.UsesSharedHost == true)
                {
                    workspace.Host.Dock = DockStyle.None;
                    workspace.Host.Bounds = Rectangle.Empty;
                    workspace.Host.Visible = false;
                    continue;
                }
                workspace.Host.Dock = DockStyle.None;
                bool requiresVisibleInitialization = workspace.Session.FlashBridge.Engine == GameEngineKind.Ruffle
                    && workspace.Session.State == ClientSessionState.Initializing;
                workspace.Host.Bounds = IsSupportRenderingSuppressed(workspace.Session)
                    ? new Rectangle(-1, -1, 1, 1)
                    : bounds.IsEmpty && (requiresVisibleInitialization || IsSupportControlled(workspace.Session))
                    ? GamePanel.ClientRectangle
                    : bounds;
                ApplyClientSurfaceClip(workspace);

                if (!forceNativeLayout || workspace.Host.Bounds.IsEmpty)
                    continue;

                Rectangle hostBounds = workspace.Host.Bounds;
                if (workspace.Host.IsHandleCreated)
                {
                    SetWindowPos(
                        workspace.Host.Handle,
                        IntPtr.Zero,
                        hostBounds.X,
                        hostBounds.Y,
                        hostBounds.Width,
                        hostBounds.Height,
                        SwpNoActivate | SwpNoZOrder | SwpFrameChanged);
                }

                workspace.Host.PerformLayout();
                if (workspace.ClientControl != null
                    && workspace.ClientControl.IsHandleCreated
                    && workspace.ClientControl.Visible)
                {
                    SetWindowPos(
                        workspace.ClientControl.Handle,
                        IntPtr.Zero,
                        0,
                        0,
                        workspace.Host.ClientSize.Width,
                        workspace.Host.ClientSize.Height,
                        SwpNoActivate | SwpNoZOrder | SwpFrameChanged);
                }
            }
        }

        private void HandleModernWindowStateChange()
        {
            FormWindowState currentState = WindowState;
            bool restoredFromMinimized = lastObservedWindowState == FormWindowState.Minimized
                && currentState != FormWindowState.Minimized;
            lastObservedWindowState = currentState;

            if (!restoredFromMinimized || !modernShellActive || IsDisposed || Disposing)
                return;

            BeginInvoke(new Action(RestoreModernShellAfterMinimize));
        }

        private void RestoreModernShellAfterMinimize()
        {
            if (!modernShellActive
                || modernShellHost == null
                || IsDisposed
                || Disposing
                || WindowState == FormWindowState.Minimized)
            {
                return;
            }

            ApplyModernWindowFrameLayout();
            GamePanel.PerformLayout();
            modernShellHost.Bounds = GamePanel.ClientRectangle;
            modernShellHost.RefreshAfterWindowRestore();
            ApplyModernClientSurfaceLayout(true);
            RestoreWorkspaceZOrder();
            GamePanel.Invalidate(true);
        }

        private void ApplyModernWorkspaceZOrder()
        {
            if (!modernShellActive || modernShellHost == null)
                return;

            LayoutLegionnairePreviews();
            // Keep a stable sibling order: repeatedly raising the web host and
            // then the ActiveX previews makes the entire shell repaint/flicker.
            var surfaces = new List<Control>();
            foreach (var preview in legionnairePreviews)
                if (preview != null && preview.Host.Visible) surfaces.Add(preview.Host);
            ClientSession active = clientSessions?.ActiveSession;
            if (!homeWorkspaceVisible && !modernGameViewportBounds.IsEmpty && active != null
                && clientWorkspaces.TryGetValue(active, out ClientWorkspaceState workspace)
                && !((workspace.Session.FlashBridge as RuffleFlashBridge)?.UsesSharedHost == true))
                surfaces.Add(workspace.Host);
            surfaces.Add(modernShellHost);
            ApplyModernSurfaceOrder(GamePanel.Controls, surfaces);
        }

        private static void ApplyModernSurfaceOrder(Control.ControlCollection controls, IList<Control> surfaces)
        {
            for (int i = 0; i < surfaces.Count; i++)
                if (controls.GetChildIndex(surfaces[i]) != i)
                    controls.SetChildIndex(surfaces[i], i);
        }

        private void RequestModernUiStateRefresh()
        {
            modernShellHost?.RequestStatePublication();
        }

        private void ApplyClientSurfaceClip(ClientWorkspaceState workspace)
        {
            if (modernShellActive && !workspace.Session.IsReady)
            {
                if (!workspace.ModernLoadingClipped)
                {
                    var previous = workspace.Host.Region;
                    workspace.Host.Region = new Region(Rectangle.Empty);
                    previous?.Dispose();
                    workspace.ModernLoadingClipped = true;
                }
                return;
            }
            workspace.ModernLoadingClipped = false;
            ApplyFooterClip(workspace.Host);
        }

        internal JObject BuildModernUiBootstrap()
        {
            // Covers Ctrl held while the windowed Flash control owns keyboard focus.
            if (!modernBotManagerV2Unlocked)
            {
                bool held = ContainsFocus && Form.ActiveForm == this && WindowState != FormWindowState.Minimized
                    && (Control.ModifierKeys & Keys.Control) == Keys.Control;
                if (!held) modernControlHoldStarted = 0;
                else if (modernControlHoldStarted == 0) modernControlHoldStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                else if ((System.Diagnostics.Stopwatch.GetTimestamp() - modernControlHoldStarted) / (double)System.Diagnostics.Stopwatch.Frequency >= 10)
                    modernBotManagerV2Unlocked = true;
            }
            ClientSession active = CaptureActiveSession();
            JArray sessions = new JArray();
            if (clientSessions != null)
            {
                foreach (ClientSession session in clientSessions.Sessions)
                {
                    bool botRunning = session.BotEngine != null && session.BotEngine.IsRunning;
                    int commandCount = session.BotEngine?.Configuration?.Commands?.Count
                        ?? session.BotDocument.Configuration?.Commands?.Count
                        ?? 0;
                    sessions.Add(new JObject
                    {
                        ["id"] = session.Id.ToString("D"),
                        ["title"] = session.DisplayName,
                        ["state"] = session.State.ToString(),
                        ["isReady"] = session.IsReady,
                        ["engine"] = session.FlashBridge.Engine.ToString(),
                        ["isActive"] = ReferenceEquals(active, session),
                        ["supportControlled"] = IsSupportControlled(session),
                        ["isLoggedIn"] = session.GameState.IsLoggedIn,
                        ["loadProgress"] = session.LoadProgress,
                        ["ping"] = session.LatestPingLatency.HasValue
                            ? new JValue(session.LatestPingLatency.Value)
                            : JValue.CreateNull(),
                        ["botRunning"] = botRunning,
                        ["botName"] = session.BotDocument.DisplayName,
                        ["botIndex"] = session.BotEngine?.Index ?? 0,
                        ["commandCount"] = commandCount
                    });
                }
            }

            bool activeBotRunning = active?.BotEngine != null && active.BotEngine.IsRunning;
            int activeCommandCount = active?.BotEngine?.Configuration?.Commands?.Count
                ?? active?.BotDocument.Configuration?.Commands?.Count
                ?? 0;
            int activeIndex = active?.BotEngine?.Index ?? 0;
            string activeAction = null;
            if (active != null
                && active.BotEngine?.Configuration?.Commands != null
                && activeIndex >= 0
                && activeIndex < active.BotEngine.Configuration.Commands.Count)
            {
                activeAction = active.BotEngine.Configuration.Commands[activeIndex]?.GetType().Name;
            }

            return new JObject
            {
                ["version"] = AppVersion,
                ["systemMetrics"] = new JObject { ["cpuPercent"] = footerCpuPercent, ["memoryBytes"] = footerMemoryBytes,
                    ["boosting"] = footerBoostActive, ["memoryBusy"] = footerMemoryBusy,
                    ["canReclaimMemory"] = !footerMemoryBusy && DateTime.UtcNow >= footerMemoryCooldown },
                ["onboardingRequired"] = AppPreferences.IsOnboardingRequired,
                ["nativeTooltips"] = true,
                ["workspace"] = modernWorkspace,
                ["legionnaire"] = BuildLegionnaireState(),
                ["accountsRuntime"] = BuildAccountsRuntime(),
                ["accountPreviews"] = BuildAccountPreviewStatuses(),
                ["homeVisible"] = homeWorkspaceVisible,
                ["botManagerV2Unlocked"] = modernBotManagerV2Unlocked,
                ["hideDeviceStats"] = GetDesktopPreferences().HideDeviceStats,
                ["windowState"] = WindowState.ToString(),
                ["activeSessionId"] = active?.Id.ToString("D"),
                ["multiClientEnabled"] = IsMultiClientEnabled,
                ["canCreateClient"] = IsMultiClientEnabled
                    && clientSessions != null
                    && clientSessions.Sessions.Count < clientSessions.MaximumSessions,
                ["sessions"] = sessions,
                ["activeBot"] = new JObject
                {
                    ["running"] = activeBotRunning,
                    ["name"] = active?.BotDocument.DisplayName ?? "Untitled Bot",
                    ["index"] = activeIndex,
                    ["commandCount"] = activeCommandCount,
                    ["activeAction"] = activeAction,
                    ["runtime"] = FormatModernRuntime()
                },
                ["update"] = new JObject
                {
                    ["available"] = availableUpdate != null,
                    ["version"] = availableUpdate?.Version.ToString(3) ?? string.Empty,
                    ["isPrerelease"] = availableUpdate != null && availableUpdate.IsPrerelease,
                    ["installing"] = updateOperationRunning
                },
                ["location"] = BuildModernLocationState(active),
                ["options"] = BuildModernOptionsState(active)
            };
        }

        internal JToken InvokeModernUiAction(string method, JObject parameters)
        {
            if (method.StartsWith("bots.editor.", StringComparison.Ordinal))
                return InvokeModernBotEditor(method, parameters);
            if (method.StartsWith("workspace.", StringComparison.Ordinal)
                || method.StartsWith("plugins.", StringComparison.Ordinal)
                || method.StartsWith("home.content.", StringComparison.Ordinal)
                || method.StartsWith("settings.", StringComparison.Ordinal))
                return InvokeWorkbench(method, parameters);
            if (method.StartsWith("accounts.", StringComparison.Ordinal)) return InvokeAccounts(method, parameters);
            if (method == "legionnaire.previews") return UpdateLegionnairePreviews(parameters);
            if (method.StartsWith("legionnaire.", StringComparison.Ordinal)) return InvokeLegionnaire(method, parameters);
            if (method.StartsWith("repository.", StringComparison.Ordinal)) return InvokeRepository(method, parameters);
            switch (method)
            {
                case "ui.footerOverlay": return SetFooterOverlay(parameters);
                case "footer.action": return InvokeFooterAction(parameters);
                case "app.getBootstrap":
                    return BuildModernUiBootstrap();
                case "navigation.home":
                    modernWorkspace = null;
                    ShowHome();
                    return Accepted();
                case "navigation.client":
                    modernWorkspace = null;
                    ClientSession activeSession = CaptureActiveSession();
                    if (activeSession == null || activeSession.IsDisposed)
                    {
                        throw new ModernUiActionException(
                            "SESSION_NOT_FOUND",
                            "Create an AQW client before opening this workspace.");
                    }
                    ShowModernSession(activeSession);
                    return Accepted();
                case "sessions.activate":
                    modernWorkspace = null;
                    ShowModernSession(RequireModernSession(parameters));
                    return Accepted();
                case "sessions.create":
                    if (!TryAddClient(false))
                        throw new ModernUiActionException(
                            "CLIENT_CREATE_UNAVAILABLE",
                            IsMultiClientEnabled
                                ? "Another AQW client could not be created."
                                : "Enable experimental multi-client mode in Settings > General first.");
                    return Accepted();
                case "sessions.close":
                    if (!CloseClient(RequireModernSession(parameters), true))
                        throw new ModernUiActionException("CLIENT_NOT_CLOSED", "The client was not closed.");
                    return Accepted();
                case "bots.start":
                    if (modernWorkspace == "bot-manager-v2") RequireActiveModernSession(parameters);
                    else ShowModernSession(RequireModernSession(parameters));
                    StartBotFromShortcut();
                    return Accepted();
                case "bots.stop":
                    if (modernWorkspace == "bot-manager-v2") RequireActiveModernSession(parameters);
                    else ShowModernSession(RequireModernSession(parameters));
                    StopBotFromShortcut();
                    return Accepted();
                case "location.refresh":
                    RefreshModernLocation(RequireActiveModernSession(parameters));
                    return Accepted();
                case "location.pads":
                    return GetModernPadsForCell(
                        RequireActiveModernSession(parameters),
                        parameters.Value<string>("cell"));
                case "location.move":
                    MoveModernLocation(
                        RequireActiveModernSession(parameters),
                        parameters.Value<string>("cell"),
                        parameters.Value<string>("pad"));
                    return Accepted();
                case "options.toggle":
                    ToggleModernOption(RequireModernSession(parameters), parameters.Value<string>("option"));
                    return Accepted();
                case "updates.install":
                    QueueModernUpdateInstall();
                    return Accepted();
                case "tools.open":
                    OpenModernTool(parameters.Value<string>("tool"));
                    return Accepted();
                case "home.getState":
                    return ParseHomeBridgeResponse(homeBridge.GetState());
                case "home.accounts.save":
                    return ParseHomeBridgeResponse(homeBridge.SaveAccount(
                        parameters.Value<string>("label"),
                        parameters.Value<string>("username"),
                        parameters.Value<string>("password")));
                case "home.accounts.remove":
                    return ParseHomeBridgeResponse(homeBridge.RemoveAccount(parameters.Value<string>("id")));
                case "home.accounts.open":
                    return ParseHomeBridgeResponse(homeBridge.OpenAccount(parameters.Value<string>("id")));
                case "home.botFolder":
                    return ParseHomeBridgeResponse(homeBridge.OpenBotFolder());
                case "home.doctor.begin":
                    return ParseHomeBridgeResponse(homeBridge.BeginCompatibilityCheck());
                case "home.doctor.status":
                    return ParseHomeBridgeResponse(homeBridge.GetCompatibilityCheckStatus(
                        parameters.Value<string>("requestId")));
                case "home.doctor.copy":
                    return ParseHomeBridgeResponse(homeBridge.CopyCompatibilityCheckResults(
                        parameters.Value<string>("requestId")));
                case "home.report.begin":
                    return ParseHomeBridgeResponse(homeBridge.BeginIssueReport(
                        parameters.Value<string>("category"),
                        parameters.Value<string>("subject"),
                        parameters.Value<string>("version"),
                        parameters.Value<string>("details"),
                        parameters.Value<string>("steps"),
                        false,
                        parameters.Value<double?>("startedAt") ?? 0d));
                case "home.report.status":
                    return ParseHomeBridgeResponse(homeBridge.GetIssueReportStatus(
                        parameters.Value<string>("requestId")));
                case "home.link.open":
                    return OpenModernHomeLink(parameters.Value<string>("address"));
                case "window.beginDrag":
                    QueueModernWindowDrag();
                    return Accepted();
                case "window.minimize":
                    WindowState = FormWindowState.Minimized;
                    return Accepted();
                case "window.toggleMaximize":
                    ToggleModernWindowState();
                    return Accepted();
                case "window.close":
                    BeginInvoke(new Action(delegate
                    {
                        if (!IsDisposed && !Disposing)
                            Close();
                    }));
                    return Accepted();
                default:
                    throw new ModernUiActionException("UNKNOWN_METHOD", "The requested UI action is not available.");
            }
        }

        internal async Task<JToken> InvokeModernUiActionAsync(string method, JObject parameters, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (method == "location.refresh")
            {
                await RefreshModernLocationAsync(RequireActiveModernSession(parameters), cancellation);
                return Accepted();
            }
            if (method == "location.pads")
                return await GetModernPadsForCellAsync(RequireActiveModernSession(parameters), parameters.Value<string>("cell"), cancellation);
            return InvokeModernUiAction(method, parameters);
        }

        private GameUiReadOperation locationRead;

        private GameUiReadOperation BeginLocationRead(ClientSession session, CancellationToken cancellation)
        {
            if (!session.GameState.IsLoggedIn)
                throw new ModernUiActionException("PLAYER_NOT_READY", "Log in before reading map locations.");
            locationRead?.Cancel();
            return locationRead = new GameUiReadOperation(session,
                () => !IsDisposed && !Disposing && ReferenceEquals(CaptureActiveSession(), session), cancellation);
        }

        private async Task RefreshModernLocationAsync(ClientSession session, CancellationToken cancellation)
        {
            using (GameUiReadOperation read = BeginLocationRead(session, cancellation))
            {
                string[] cells = await read.ReadAsync<string[]>("GetCells") ?? new string[0];
                List<string> pads = await read.ReadAsync<List<string>>("GetPads") ?? new List<string>();
                string cell = await read.ReadAsync<string>("Cell");
                string pad = await read.ReadAsync<string>("Pad");
                read.Guard();
                CacheModernPadChoices(session, cell, pads);
                cbCells.Items.Clear(); cbCells.Items.AddRange(cells); cbCells.Text = cell ?? string.Empty;
                cbPads.Items.Clear(); cbPads.Items.AddRange(pads.ToArray());
                foreach (string preset in presetPads)
                    if (!pads.Any(value => string.Equals(value, preset, StringComparison.OrdinalIgnoreCase))) cbPads.Items.Add(preset);
                cbPads.Text = string.IsNullOrWhiteSpace(pad) ? "Spawn" : pad;
            }
            RequestModernUiStateRefresh();
        }

        private async Task<JObject> GetModernPadsForCellAsync(ClientSession session, string cell, CancellationToken cancellation)
        {
            string requestedCell = (cell ?? string.Empty).Trim();
            if (requestedCell.Length < 1 || requestedCell.Length > 80)
                throw new ModernUiActionException("INVALID_CELL", "Choose a valid cell.");
            using (GameUiReadOperation read = BeginLocationRead(session, cancellation))
            {
                string[] cells = await read.ReadAsync<string[]>("GetCells") ?? new string[0];
                if (!cells.Any(value => string.Equals(value, requestedCell, StringComparison.OrdinalIgnoreCase)))
                    throw new ModernUiActionException("INVALID_CELL", "That cell is not available in the current map.");
                string current = await read.ReadAsync<string>("Cell");
                List<string> pads;
                if (string.Equals(current, requestedCell, StringComparison.OrdinalIgnoreCase))
                    pads = await read.ReadAsync<List<string>>("GetPads");
                else
                {
                    Grimoire.Game.Data.Cell info = await read.ReadAsync<Grimoire.Game.Data.Cell>("GetCellInfo", requestedCell);
                    pads = info?.Pads;
                }
                List<string> available = (pads ?? new List<string>()).Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                read.Guard();
                CacheModernPadChoices(session, requestedCell, available);
                return new JObject { ["cell"] = requestedCell, ["pads"] = new JArray(available) };
            }
        }

        private static JObject Accepted()
        {
            return new JObject { ["accepted"] = true };
        }

        // UI adapter only: the legacy manager still owns loading, saving and execution.
        private JToken InvokeModernBotEditor(string method, JObject parameters)
        {
            ClientSession session = RequireActiveModernSession(parameters);
            BotManager manager = BotManager.Instance;
            manager.BindSessions(ClientSessions);
            if (!ReferenceEquals(manager.BoundSession, session))
                throw new ModernUiActionException("SESSION_NOT_ACTIVE", "Select the client again before editing its bot.");
            using (ClientSessionContext.Push(session))
            {
                if (method == "bots.editor.catalog")
                {
                    return new JArray(typeof(IBotCommand).Assembly.GetTypes()
                        .Where(type => typeof(IBotCommand).IsAssignableFrom(type) && !type.IsAbstract
                            && type.Namespace != null && type.Namespace.StartsWith("Grimoire.Botting.Commands", StringComparison.Ordinal)
                            && type.GetConstructor(Type.EmptyTypes) != null)
                        .OrderBy(type => type.FullName, StringComparer.Ordinal)
                        .Select(type => new JObject { ["type"] = type.FullName + ", Grimoire", ["name"] = type.Name,
                            ["group"] = type.Namespace.Substring("Grimoire.Botting.Commands".Length).Trim('.') }));
                }
                if (method == "bots.editor.state") return BuildModernBotEditorState(session, manager);
                if (session.BotEngine?.IsRunning == true)
                    throw new ModernUiActionException("BOT_RUNNING", "Stop the bot before changing its document.");
                string current = JsonConvert.SerializeObject(manager.SaveConfiguration(), BotJson.CreateSettings(DefaultValueHandling.Include));
                if (!string.Equals(ModernBotRevision(current), parameters.Value<string>("revision"), StringComparison.Ordinal))
                    throw new ModernUiActionException("BOT_DOCUMENT_CHANGED", "The bot changed in another window. Refresh before editing.");
                if (method == "bots.editor.load") manager.ShowLoadBotDialog(this);
                else if (method == "bots.editor.save")
                {
                    // Invoke the same native picker, serializer and saved-document bookkeeping.
                    manager.ShowSaveBotDialog(this);
                }
                else if (method == "bots.editor.apply")
                {
                    JObject document = JObject.Parse(current);
                    ApplyModernBotEdit(document, parameters);
                    Configuration configuration;
                    try
                    {
                        configuration = JsonConvert.DeserializeObject<Configuration>(document.ToString(Formatting.None),
                            BotJson.CreateSettings(DefaultValueHandling.Include));
                        ValidateModernBotConfiguration(configuration, manager);
                    }
                    catch (Exception)
                    {
                        throw new ModernUiActionException("INVALID_BOT_EDIT", "The values are not valid for this GBot. Check field types and allowed ranges.");
                    }
                    session.BotDocument.Commit(configuration);
                    // The legacy manager keeps its save metadata in separate text controls.
                    if (parameters.Value<string>("key") == "Author")
                        manager.Controls.Find("txtAuthor", true).First().Text = configuration.Author ?? string.Empty;
                    if (parameters.Value<string>("key") == "Description")
                        manager.Controls.Find("txtDescription", true).First().Text = configuration.Description ?? string.Empty;
                }
                else throw new ModernUiActionException("UNKNOWN_METHOD", "That bot editor action is unavailable.");
                RequestModernUiStateRefresh();
                return BuildModernBotEditorState(session, manager);
            }
        }

        private static string ModernBotRevision(string content)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(content)));
        }

        private static JObject BuildModernBotEditorState(ClientSession session, BotManager manager)
        {
            string content = JsonConvert.SerializeObject(manager.SaveConfiguration(), BotJson.CreateSettings(DefaultValueHandling.Include));
            return new JObject { ["sessionId"] = session.Id.ToString(), ["name"] = session.BotDocument.DisplayName,
                ["revision"] = ModernBotRevision(content), ["dirty"] = session.BotDocument.IsDirty,
                ["configuration"] = JObject.Parse(content) };
        }

        private static JArray ModernBotList(JToken value)
        {
            return value as JArray ?? (value as JObject)?["$values"] as JArray;
        }

        private static void ApplyModernBotEdit(JObject document, JObject parameters)
        {
            string operation = parameters.Value<string>("operation");
            if (operation == "field")
            {
                string key = parameters.Value<string>("key");
                if (string.IsNullOrEmpty(key) || key.StartsWith("$", StringComparison.Ordinal) || key == "Commands"
                    || document.Property(key) == null || parameters["value"] == null)
                    throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose an editable bot field.");
                // Preserve collection metadata rather than asking the page to manufacture CLR types.
                JArray list = ModernBotList(document[key]);
                if (list != null)
                {
                    JArray replacement = parameters["value"] as JArray;
                    if (replacement == null || replacement.Count > 10000)
                        throw new ModernUiActionException("INVALID_BOT_EDIT", "Enter a valid list with up to 10,000 entries.");
                    list.ReplaceAll(replacement.Select(value => value.DeepClone()).ToArray());
                }
                else document[key] = parameters["value"].DeepClone();
                return;
            }
            JArray commands = ModernBotList(document["Commands"]);
            if (commands == null) throw new ModernUiActionException("INVALID_BOT_EDIT", "The command list is unavailable.");
            int index = parameters.Value<int?>("index") ?? -1;
            if (operation == "insert")
            {
                if (index < 0 || index > commands.Count || commands.Count >= 10000)
                    throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose a valid insertion point (up to 10,000 commands).");
                string typeName = parameters.Value<string>("type");
                try
                {
                    IBotCommand command = JsonConvert.DeserializeObject<IBotCommand>(
                        new JObject { ["$type"] = typeName }.ToString(), BotJson.CreateSettings(DefaultValueHandling.Include));
                    if (command == null) throw new InvalidOperationException();
                    foreach (var property in command.GetType().GetProperties().Where(property => property.PropertyType == typeof(string)
                        && property.CanRead && property.GetSetMethod() != null && property.GetIndexParameters().Length == 0))
                        if (property.GetValue(command) == null) property.SetValue(command, string.Empty);
                    commands.Insert(index, JToken.FromObject(command, JsonSerializer.Create(BotJson.CreateSettings(DefaultValueHandling.Include))));
                }
                catch (Exception) { throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose a supported legacy command."); }
                return;
            }
            if (index < 0 || index >= commands.Count)
                throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose a command first.");
            if (operation == "replace")
            {
                JObject replacement = parameters["value"] as JObject;
                if (replacement == null || !JToken.DeepEquals(replacement["$type"], commands[index]["$type"]))
                    throw new ModernUiActionException("INVALID_BOT_EDIT", "The command type must remain unchanged.");
                commands[index] = replacement.DeepClone();
            }
            else if (operation == "remove") commands.RemoveAt(index);
            else if (operation == "duplicate" && commands.Count < 10000) commands.Insert(index + 1, commands[index].DeepClone());
            else if (operation == "move")
            {
                int target = parameters.Value<int?>("target") ?? -1;
                if (target < 0 || target >= commands.Count) throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose a valid command position.");
                JToken command = commands[index]; commands.RemoveAt(index); commands.Insert(target, command);
            }
            else throw new ModernUiActionException("INVALID_BOT_EDIT", "Choose a supported edit action.");
        }

        private static void ValidateModernBotConfiguration(Configuration value, BotManager manager)
        {
            if (value == null || value.Commands == null || value.Commands.Count > 10000 || value.Commands.Any(command => command == null)
                || value.Skills == null || value.Skills.Any(item => item == null)
                || value.Quests == null || value.Quests.Any(item => item == null)
                || value.Boosts == null || value.Boosts.Any(item => item == null)
                || value.Drops == null || value.Drops.Any(item => item == null)
                || value.Items == null || value.Items.Any(item => item == null)
                || value.NotifyUponDrop == null || value.NotifyUponDrop.Any(item => item == null))
                throw new ArgumentException();
            var ranges = new Dictionary<string, string> { ["SkillDelay"] = "numSkillD", ["RelogDelay"] = "numRelogDelay",
                ["BotDelay"] = "numBotDelay", ["WalkSpeed"] = "numWalkSpeed", ["RestMp"] = "numRestMP",
                ["RestHp"] = "numRest", ["DropDelay"] = "numDropDelay" };
            foreach (var range in ranges)
            {
                var control = manager.Controls.Find(range.Value, true).First() as NumericUpDown;
                decimal number = Convert.ToDecimal(typeof(Configuration).GetProperty(range.Key).GetValue(value));
                if (number < control.Minimum || number > control.Maximum) throw new ArgumentOutOfRangeException();
            }
            if (!string.IsNullOrEmpty(value.Description) && value.Description.StartsWith("{\\rtf", StringComparison.Ordinal))
                using (var preview = new RichTextBox()) preview.Rtf = value.Description;
        }

        private ClientSession RequireModernSession(JObject parameters)
        {
            string id = parameters.Value<string>("sessionId");
            ClientSession session = FindClientById(id);
            if (session == null || session.IsDisposed)
                throw new ModernUiActionException("SESSION_NOT_FOUND", "That AQW client is no longer available.");
            if (IsSupportControlled(session))
                throw new ModernUiActionException("SESSION_SUPPORT_CONTROLLED", "Turn off Support for this account in Bots > Legionnaire before controlling it.");
            return session;
        }

        private ClientSession RequireActiveModernSession(JObject parameters)
        {
            ClientSession session = RequireModernSession(parameters);
            if (!ReferenceEquals(CaptureActiveSession(), session))
            {
                throw new ModernUiActionException(
                    "SESSION_NOT_ACTIVE",
                    "Select that AQW client before changing its location.");
            }
            return session;
        }

        private JObject BuildModernLocationState(ClientSession session)
        {
            string currentCell = cbCells.Text ?? string.Empty;
            List<string> actualPads = GetCachedModernPadChoices(session, currentCell);
            return new JObject
            {
                ["available"] = session != null && session.GameState.IsLoggedIn,
                ["cell"] = currentCell,
                ["pad"] = cbPads.Text ?? string.Empty,
                ["cells"] = new JArray(cbCells.Items.Cast<object>()
                    .Select(item => item == null ? string.Empty : item.ToString())
                    .Where(value => !string.IsNullOrWhiteSpace(value))),
                ["pads"] = new JArray(actualPads)
            };
        }

        private void RefreshModernLocation(ClientSession session)
        {
            using (ClientSessionContext.Push(session))
            {
                if (!Player.IsLoggedIn)
                    throw new ModernUiActionException("PLAYER_NOT_READY", "Log in before reading the current location.");

                string[] cells = World.Cells ?? new string[0];
                List<string> pads = World.Pads ?? new List<string>();
                CacheModernPadChoices(session, Player.Cell, pads);
                cbCells.Items.Clear();
                cbCells.Items.AddRange(cells);
                cbCells.Text = Player.Cell ?? string.Empty;

                cbPads.Items.Clear();
                cbPads.Items.AddRange(pads.ToArray());
                foreach (string preset in presetPads)
                {
                    if (!pads.Any(value => string.Equals(value, preset, StringComparison.OrdinalIgnoreCase)))
                        cbPads.Items.Add(preset);
                }
                cbPads.Text = Player.Pad ?? string.Empty;
            }
            RequestModernUiStateRefresh();
        }

        private JObject GetModernPadsForCell(ClientSession session, string cell)
        {
            string requestedCell = (cell ?? string.Empty).Trim();
            if (requestedCell.Length < 1 || requestedCell.Length > 80)
                throw new ModernUiActionException("INVALID_CELL", "Choose a valid cell.");

            List<string> pads;
            using (ClientSessionContext.Push(session))
            {
                if (!Player.IsLoggedIn)
                    throw new ModernUiActionException("PLAYER_NOT_READY", "Log in before reading map pads.");

                string[] cells = World.Cells ?? new string[0];
                if (!cells.Any(value => string.Equals(value, requestedCell, StringComparison.OrdinalIgnoreCase)))
                    throw new ModernUiActionException("INVALID_CELL", "That cell is not available in the current map.");

                if (string.Equals(Player.Cell, requestedCell, StringComparison.OrdinalIgnoreCase))
                {
                    pads = World.Pads ?? new List<string>();
                }
                else
                {
                    Grimoire.Game.Data.Cell cellInfo = World.CellInfo(requestedCell);
                    pads = cellInfo?.Pads ?? new List<string>();
                }
            }

            List<string> availablePads = pads
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            CacheModernPadChoices(session, requestedCell, availablePads);
            return new JObject
            {
                ["cell"] = requestedCell,
                ["pads"] = new JArray(availablePads)
            };
        }

        private void CacheModernPadChoices(ClientSession session, string cell, IEnumerable<string> pads)
        {
            if (session == null || string.IsNullOrWhiteSpace(cell))
                return;
            if (!modernPadChoices.TryGetValue(session.Id, out Dictionary<string, List<string>> byCell))
            {
                byCell = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                modernPadChoices.Add(session.Id, byCell);
            }
            byCell[cell.Trim()] = (pads ?? Enumerable.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private List<string> GetCachedModernPadChoices(ClientSession session, string cell)
        {
            if (session != null
                && !string.IsNullOrWhiteSpace(cell)
                && modernPadChoices.TryGetValue(session.Id, out Dictionary<string, List<string>> byCell)
                && byCell.TryGetValue(cell.Trim(), out List<string> pads))
            {
                return new List<string>(pads);
            }
            return new List<string>();
        }

        private void QueueModernUpdateInstall()
        {
            UpdateRelease release = availableUpdate;
            if (release == null)
                throw new ModernUiActionException("UPDATE_NOT_AVAILABLE", "No application update is currently available.");
            if (updateOperationRunning)
                throw new ModernUiActionException("UPDATE_IN_PROGRESS", "The update is already being downloaded.");

            BeginInvoke(new Action(async delegate
            {
                await InstallApplicationReleaseAsync(release, null);
            }));
        }

        private void MoveModernLocation(ClientSession session, string cell, string pad)
        {
            string requestedCell = (cell ?? string.Empty).Trim();
            string requestedPad = (pad ?? string.Empty).Trim();
            if (requestedCell.Length < 1 || requestedCell.Length > 80
                || requestedPad.Length < 1 || requestedPad.Length > 80)
            {
                throw new ModernUiActionException("INVALID_LOCATION", "Choose a valid cell and pad.");
            }

            using (ClientSessionContext.Push(session))
            {
                if (!Player.IsLoggedIn || !Player.IsAlive)
                    throw new ModernUiActionException("PLAYER_NOT_READY", "The character must be logged in and alive before moving.");

                string[] cells = World.Cells ?? new string[0];
                if (!cells.Any(value => string.Equals(value, requestedCell, StringComparison.OrdinalIgnoreCase)))
                    throw new ModernUiActionException("INVALID_CELL", "That cell is not available in the current map.");

                Player.MoveToCell(requestedCell, requestedPad);
                cbCells.Text = requestedCell;
                cbPads.Text = requestedPad;
            }
            RequestModernUiStateRefresh();
        }

        private static JObject ParseHomeBridgeResponse(string json)
        {
            try
            {
                return JObject.Parse(json ?? string.Empty);
            }
            catch (JsonException)
            {
                throw new ModernUiActionException(
                    "HOME_RESPONSE_INVALID",
                    "The Grimoire Home service returned an invalid response.");
            }
        }

        private JObject OpenModernHomeLink(string address)
        {
            string normalized = (address ?? string.Empty).Trim();
            bool allowed = string.Equals(
                    normalized,
                    "https://unknownsecurity.github.io/grimoire-exodus/#contact",
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    normalized,
                    "https://github.com/UnknownSecurity/grimoire-exodus/security/advisories/new",
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    normalized,
                    "https://github.com/UnknownSecurity/grimoire-mobile/releases/latest",
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    normalized,
                    "https://www.reddit.com/user/Helpful_Cow466/",
                    StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith(
                    "https://github.com/UnknownSecurity/grimoire-exodus/issues/",
                    StringComparison.OrdinalIgnoreCase);
            if (!allowed)
                throw new ModernUiActionException("LINK_NOT_ALLOWED", "That link is not available from Grimoire Home.");
            return ParseHomeBridgeResponse(homeBridge.OpenWebsite(normalized));
        }

        private void ShowModernSession(ClientSession session)
        {
            ShowClientSession(session);
            RequestModernUiStateRefresh();
        }

        private void PrepareModernWindowFrame()
        {
            if (modernWindowFramePrepared)
                return;

            legacyFormBorderStyle = FormBorderStyle;
            legacyMinimumSize = MinimumSize;
            legacyRootPadding = Padding;
            legacyGamePanelDock = GamePanel.Dock;
            legacyGamePanelBounds = GamePanel.Bounds;
            modernWindowFramePrepared = true;
            MinimumSize = GetModernMinimumSize();
            FormBorderStyle = FormBorderStyle.None;
            ApplyModernWindowShadow();
        }

        private void ApplyModernWindowFrameLayout()
        {
            if (!modernWindowFramePrepared)
                return;

            SuspendLayout();
            try
            {
                Padding = GetModernWindowPadding();
                MinimumSize = GetModernMinimumSize();
                GamePanel.Dock = DockStyle.Fill;
                ApplyModernWindowShadow();
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private void RestoreLegacyWindowFrame()
        {
            if (!modernWindowFramePrepared)
                return;

            SuspendLayout();
            try
            {
                Padding = legacyRootPadding;
                GamePanel.Dock = legacyGamePanelDock;
                GamePanel.Bounds = legacyGamePanelBounds;
                MinimumSize = legacyMinimumSize;
                modernWindowFramePrepared = false;
                FormBorderStyle = legacyFormBorderStyle;
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private void UpdateModernWindowFrame()
        {
            if (!modernShellActive)
                return;

            Padding desiredPadding = GetModernWindowPadding();
            if (Padding != desiredPadding)
                Padding = desiredPadding;
            RequestModernUiStateRefresh();
        }

        private Padding GetModernWindowPadding()
        {
            return WindowState == FormWindowState.Maximized
                ? Padding.Empty
                : new Padding(
                    ModernResizeBorderWidth,
                    0,
                    ModernResizeBorderWidth,
                    ModernResizeBorderWidth);
        }

        private Size GetModernMinimumSize()
        {
            double scale = Math.Max(1d, DeviceDpi / 96d);
            return new Size(
                (int)Math.Round(ModernMinimumWidthLogicalPixels * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(ModernMinimumHeightLogicalPixels * scale, MidpointRounding.AwayFromZero));
        }

        private void ApplyModernWindowShadow()
        {
            if (!modernWindowFramePrepared
                || !IsHandleCreated
                || Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                return;
            }

            try
            {
                int policy = DwmNcRenderingEnabled;
                DwmSetWindowAttribute(
                    Handle,
                    DwmNcRenderingPolicy,
                    ref policy,
                    sizeof(int));

                NativeDwmMargins margins = new NativeDwmMargins
                {
                    Left = 1,
                    Right = 1,
                    Top = 1,
                    Bottom = 1
                };
                DwmExtendFrameIntoClientArea(Handle, ref margins);
            }
            catch (DllNotFoundException)
            {
                // Pre-DWM Windows keeps the custom outline without a native shadow.
            }
            catch (EntryPointNotFoundException)
            {
                // Older DWM versions may not expose frame extension.
            }
        }

        private void QueueModernWindowDrag()
        {
            if (!modernShellActive || IsDisposed || Disposing)
                return;

            BeginInvoke(new Action(delegate
            {
                if (!modernShellActive || IsDisposed || Disposing)
                    return;
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
            }));
        }

        private void ToggleModernWindowState()
        {
            if (!modernShellActive)
                return;

            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
            }
            else
            {
                MaximizedBounds = GetModernMaximizedBounds();
                WindowState = FormWindowState.Maximized;
            }
        }

        private Rectangle GetModernMaximizedBounds()
        {
            Rectangle bounds = Screen.FromHandle(Handle).WorkingArea;
            int edgeCompensation = Math.Max(
                1,
                (int)Math.Round(
                    ModernMaximizeEdgeCompensationLogicalPixels * DeviceDpi / 96d,
                    MidpointRounding.AwayFromZero));
            bounds.Inflate(edgeCompensation, edgeCompensation);
            return bounds;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmNcCalcSize
                && modernWindowFramePrepared
                && FormBorderStyle == FormBorderStyle.None)
            {
                AdjustModernClientRect(ref message);
                return;
            }

            base.WndProc(ref message);
            if (message.Msg != WmNcHitTest
                || !modernShellActive
                || FormBorderStyle != FormBorderStyle.None
                || WindowState != FormWindowState.Normal)
            {
                return;
            }

            int packedPoint = unchecked((int)message.LParam.ToInt64());
            Point cursor = PointToClient(new Point(
                (short)(packedPoint & 0xffff),
                (short)((packedPoint >> 16) & 0xffff)));
            bool left = cursor.X < ModernResizeBorderWidth;
            bool right = cursor.X >= ClientSize.Width - ModernResizeBorderWidth;
            bool top = cursor.Y < ModernResizeBorderWidth;
            bool bottom = cursor.Y >= ClientSize.Height - ModernResizeBorderWidth;

            if (left && top)
                message.Result = (IntPtr)HtTopLeft;
            else if (right && top)
                message.Result = (IntPtr)HtTopRight;
            else if (left && bottom)
                message.Result = (IntPtr)HtBottomLeft;
            else if (right && bottom)
                message.Result = (IntPtr)HtBottomRight;
            else if (left)
                message.Result = (IntPtr)HtLeft;
            else if (right)
                message.Result = (IntPtr)HtRight;
            else if (top)
                message.Result = (IntPtr)HtTop;
            else if (bottom)
                message.Result = (IntPtr)HtBottom;
        }

        private void AdjustModernClientRect(ref Message message)
        {
            if (message.WParam == IntPtr.Zero)
            {
                NativeRect proposedWindow = (NativeRect)Marshal.PtrToStructure(
                    message.LParam,
                    typeof(NativeRect));
                int proposedTop = proposedWindow.Top;
                base.WndProc(ref message);
                NativeRect client = (NativeRect)Marshal.PtrToStructure(
                    message.LParam,
                    typeof(NativeRect));
                client.Top = proposedTop;
                Marshal.StructureToPtr(client, message.LParam, false);
                return;
            }

            NativeNcCalcSizeParams proposed = (NativeNcCalcSizeParams)Marshal.PtrToStructure(
                message.LParam,
                typeof(NativeNcCalcSizeParams));
            int top = proposed.ProposedClient.Top;
            base.WndProc(ref message);
            NativeNcCalcSizeParams adjusted = (NativeNcCalcSizeParams)Marshal.PtrToStructure(
                message.LParam,
                typeof(NativeNcCalcSizeParams));
            adjusted.ProposedClient.Top = top;
            Marshal.StructureToPtr(adjusted, message.LParam, false);
        }

        private static JObject BuildModernOptionsState(ClientSession session)
        {
            Grimoire.Botting.ClientOptionState options = session?.OptionState;
            return new JObject
            {
                ["infiniteRange"] = options != null && options.InfiniteRange,
                ["provokeCell"] = options != null && options.ProvokeMonsters,
                ["provokeMap"] = options != null && options.ProvokeAllMonsters,
                ["targetMagnet"] = options != null && options.EnemyMagnet,
                ["lagKiller"] = options != null && options.LagKiller,
                ["hidePlayers"] = options != null && options.HidePlayers,
                ["skipCutscenes"] = options != null && options.SkipCutscenes,
                ["disableAnimations"] = options != null && options.DisableAnimations,
                ["untargetSelf"] = options != null && options.Untarget,
                ["autoSaveState"] = options != null && options.SaveStateEnabled,
                ["fastWalk"] = options != null && options.WalkSpeed > 8
            };
        }

        private void ToggleModernOption(ClientSession session, string option)
        {
            if (!ReferenceEquals(CaptureActiveSession(), session))
            {
                throw new ModernUiActionException(
                    "SESSION_NOT_ACTIVE",
                    "Select that AQW client before changing its options.");
            }

            ToolStripMenuItem item;
            switch ((option ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "infinite-range":
                    item = infRangeToolStripMenuItem;
                    break;
                case "provoke-cell":
                    item = provokeToolStripMenuItem1;
                    break;
                case "provoke-map":
                    item = provokeAllMonsterInMapToolStripMenuItem;
                    break;
                case "target-magnet":
                    item = enemyMagnetToolStripMenuItem;
                    break;
                case "lag-killer":
                    item = lagKillerToolStripMenuItem;
                    break;
                case "hide-players":
                    item = hidePlayersToolStripMenuItem;
                    break;
                case "skip-cutscenes":
                    item = skipCutscenesToolStripMenuItem;
                    break;
                case "disable-animations":
                    item = disableAnimationsToolStripMenuItem;
                    break;
                case "untarget-self":
                    item = untargetSelfToolStripMenuItem;
                    break;
                case "auto-save-state":
                    item = autosaveStateToolStripMenuItem;
                    break;
                case "fast-walk":
                    item = walkSpeedToolStripMenuItem;
                    break;
                default:
                    throw new ModernUiActionException(
                        "OPTION_NOT_ALLOWED",
                        "That client option is not available in the modern shell.");
            }

            item.PerformClick();
            RequestModernUiStateRefresh();
        }

        private void OpenModernTool(string tool)
        {
            switch ((tool ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "bot-manager":
                    managerToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "settings":
                    btnSettings_Click(this, EventArgs.Empty);
                    break;
                case "quick-load":
                    quickBotsButton_Click(this, EventArgs.Empty);
                    break;
                case "load-bot":
                    loadBotToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "travel":
                    fastTravelsToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "loaders":
                    loadersgrabbersToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "hotkeys":
                    hotkeysToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "packet-logger":
                    snifferToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "packet-spammer":
                    spammerToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "packet-tamperer":
                    tampererToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "plugin-manager":
                    pluginManagerToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "bank":
                    bankToolStripMenuItem1_Click(this, EventArgs.Empty);
                    break;
                case "bank-items":
                    bankToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "bank-reload":
                    reloadToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "cosmetics":
                    cosmeticsToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "eye-dropper":
                    eyeDropperToolStripMenuItem_Click_1(this, EventArgs.Empty);
                    break;
                case "logs":
                    logsToolStripMenuItem1_Click(this, EventArgs.Empty);
                    break;
                case "notepad":
                    notepadToolStripMenuItem1_Click(this, EventArgs.Empty);
                    break;
                case "ping-monitor":
                    pingMonitorToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "immediate-login":
                    loginToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                case "ultra-kit":
                    UltraKitToolStripMenuItem_Click(this, EventArgs.Empty);
                    break;
                default:
                    throw new ModernUiActionException("TOOL_NOT_ALLOWED", "That tool is not available in the modern shell yet.");
            }
        }

        private string FormatModernRuntime()
        {
            TimeSpan elapsed = DateTime.UtcNow - metricsStartedUtc;
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:00}:{1:00}:{2:00}",
                Math.Floor(elapsed.TotalHours),
                elapsed.Minutes,
                elapsed.Seconds);
        }

        private void DisposeModernShell()
        {
            locationRead?.Cancel();
            ModernShellHost host = modernShellHost;
            modernShellHost = null;
            modernShellActive = false;
            if (host == null)
                return;
            host.GameViewportChanged -= ModernShellHost_GameViewportChanged;
            host.ShellFailed -= ModernShellHost_ShellFailed;
            host.Dispose();
        }
    }
}

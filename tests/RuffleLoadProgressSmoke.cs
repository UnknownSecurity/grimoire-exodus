using Grimoire.Clients;
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

internal static class RuffleLoadProgressSmoke
{
    private const int TimeoutMilliseconds = 60000;
    private const int ReadyProgress = 100;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1 || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("A Grimoire SWF path is required.");
            return 2;
        }

        Form host = null;
        Panel workspace = null;
        RuffleFlashBridge bridge = null;
        ClientSession session = null;
        try
        {
            int progress = 0;
            string loadError = null;
            string failureStage = null;
            bool callbackProbeStarted = false;
            bool callbackProbeCompleted = false;
            bool performanceProbeCompleted = false;
            int notificationProbeCount = 0;
            System.Threading.Tasks.Task<string> backendFixture = null;
            Stopwatch performanceTimer = new Stopwatch();
            host = new Form
            {
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Left = -32000,
                Top = -32000,
                Width = 960,
                Height = 620
            };
            RuffleRendererPreference renderer = RuffleRendererPreference.Automatic;
            RuffleQualityPreference quality = RuffleQualityPreference.Automatic;
            if (args.Length >= 3 && (!Enum.TryParse(args[1], out renderer) || !Enum.TryParse(args[2], out quality)))
                throw new ArgumentException("Unsupported diagnostic choices.");
            bool forceWebGpuUnavailable = Array.IndexOf(args, "--without-webgpu") >= 0;
            bool directNotifications = Array.IndexOf(args, "--ruffle-direct-notifications") >= 0;
            bool publicAssetCache = Array.IndexOf(args, "--ruffle-public-asset-cache") >= 0;
            typeof(RuffleFlashBridge).Assembly.GetType("Grimoire.Clients.RuffleAssetOptions")
                .GetMethod("Configure", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, new object[] { publicAssetCache ? new[] { "--ruffle-public-asset-cache" } : new string[0] });
            typeof(RuffleFlashBridge).Assembly.GetType("Grimoire.Clients.RuffleNotificationBatch")
                .GetMethod("Configure", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, new object[] { directNotifications ? new[] { "--ruffle-direct-notifications" } : new string[0] });
            bridge = new RuffleFlashBridge(new RuffleDiagnosticOptions(renderer, quality));
            if (forceWebGpuUnavailable)
            {
                // Isolated smoke profile only: exercise the pinned runtime's real fallback.
                ((WebView2)bridge.HostControl).CoreWebView2InitializationCompleted += delegate
                {
                    try
                    {
                        backendFixture = ((WebView2)bridge.HostControl).CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                            "Object.defineProperty(navigator,'gpu',{value:undefined,configurable:true});");
                    }
                    catch (Exception) { loadError = "The isolated WebGPU-unavailable fixture could not initialize."; }
                };
            }
            session = new ClientSession("Ruffle load test", bridge);
            session.MarkInitializing();
            bridge.SwfLoadProgress += delegate(int value)
            {
                progress = value;
                Console.WriteLine("progress: " + value);
            };
            bridge.FlashError += delegate(
                AxShockwaveFlashObjects.AxShockwaveFlash flash,
                Exception exception,
                string function,
                object[] callbackArguments)
            {
                failureStage = function;
                loadError = exception == null ? "Unknown Ruffle failure." : exception.Message;
            };
            bridge.FlashCall += delegate(
                AxShockwaveFlashObjects.AxShockwaveFlash flash,
                string function,
                object[] callbackArguments)
            {
                if (function == "debug" && callbackArguments.Length == 1 && Convert.ToString(callbackArguments[0]).StartsWith("notification-probe-", StringComparison.Ordinal))
                {
                    if (notificationProbeCount == 0)
                    {
                        string status = bridge.Call<string>("GetBridgeStatus");
                        if (string.IsNullOrEmpty(status)) loadError = "The first batched callback could not safely re-enter ActionScript.";
                    }
                    if (Convert.ToString(callbackArguments[0]) != "notification-probe-" + notificationProbeCount) loadError = "Batched notifications changed order.";
                    notificationProbeCount++;
                    return;
                }
                if (!string.Equals(function, "debug", StringComparison.Ordinal)
                    || callbackArguments == null
                    || callbackArguments.Length == 0
                    || !string.Equals(
                        Convert.ToString(callbackArguments[0]),
                        "ruffle-reentry-probe",
                        StringComparison.Ordinal))
                {
                    return;
                }

                Stopwatch callbackTimer = Stopwatch.StartNew();
                string acknowledgement = bridge.Call<string>("GetBridgeStatus");
                if (string.IsNullOrEmpty(acknowledgement) || acknowledgement.IndexOf("\"protocol\":1", StringComparison.Ordinal) < 0)
                {
                    failureStage = "Callback readiness";
                    loadError = "The versioned bootstrap acknowledgement was unavailable.";
                    return;
                }
                callbackTimer.Stop();
                if (callbackTimer.ElapsedMilliseconds >= 5000)
                {
                    failureStage = "Host callback re-entry";
                    loadError = "A deferred Ruffle callback could not call back into ActionScript without blocking.";
                    return;
                }
                callbackProbeCompleted = true;
            };

            Stopwatch timeout = Stopwatch.StartNew();
            Timer timer = new Timer { Interval = 50 };
            timer.Tick += async delegate
            {
                // Bridge calls pump messages; do not re-enter this probe while
                // a frame-rate acknowledgement is still being processed.
                timer.Stop();
                if (progress >= ReadyProgress && session.IsReady && !callbackProbeStarted)
                {
                    callbackProbeStarted = true;
                    if (session.Performance.Enabled) loadError = "Performance capture must default off.";
                    if (session.BootstrapStatus == null || !session.BootstrapStatus.IsRuffle
                        || !session.BootstrapStatus.ByteLoaded)
                    {
                        failureStage = "Bootstrap mode";
                        loadError = "Ruffle did not acknowledge its byte-loaded bootstrap mode.";
                    }
                    if (session.BootstrapStatus.HotStateProtocol != 1) loadError = "The rebuilt bootstrap did not advertise its hot-state capability.";
                    var initialHotState = Newtonsoft.Json.Linq.JObject.Parse(bridge.Call<string>("GetHotState"));
                    if (initialHotState.Value<int>("protocol") != 1 || initialHotState.Value<bool>("ready"))
                        loadError = "The unauthenticated login screen admitted a hot-state snapshot.";
                    using (ClientSessionContext.Push(session))
                    {
                        new Grimoire.Botting.Commands.Misc.CmdSetFPS { FPS = 30 }.Execute(null).GetAwaiter().GetResult();
                        if (session.OptionState.EffectiveFramesPerSecond != 30)
                            loadError = "The stage did not acknowledge the requested 30 FPS cap.";
                        new Grimoire.Botting.Commands.Misc.CmdSetFPS { FPS = 60 }.Execute(null).GetAwaiter().GetResult();
                        if (session.OptionState.EffectiveFramesPerSecond != 60)
                            loadError = "The stage did not acknowledge the requested 60 FPS cap.";
                    }
                    session.Performance.Begin();
                    if ((string)typeof(RuffleFlashBridge).GetProperty("AssetCacheMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(bridge, null)
                        != (publicAssetCache ? "client-memory-experiment" : "disabled"))
                        loadError = "The asset cache experiment mode did not reach the live host.";
                    try
                    {
                        long compatibilityBefore = session.Performance.Snapshot()["metrics"]["BridgeCompatibilityWaitMs"].Value<long>("count");
                        var asyncMethod = typeof(RuffleFlashBridge).GetMethod("CallAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        string asyncStatus = await (System.Threading.Tasks.Task<string>)asyncMethod.MakeGenericMethod(typeof(string))
                            .Invoke(bridge, new object[] { "GetBridgeStatus", System.Threading.CancellationToken.None, false, new object[0] });
                        if (string.IsNullOrEmpty(asyncStatus) || asyncStatus.IndexOf("\"protocol\":1", StringComparison.Ordinal) < 0
                            || session.Performance.Snapshot()["metrics"]["BridgeCompatibilityWaitMs"].Value<long>("count") != compatibilityBefore)
                            loadError = "The async game callback used a compatibility wait or changed its return value.";
                    }
                    catch (Exception) { loadError = "The real Ruffle async callback failed."; }
                    string probeAck = bridge.Call<string>("SetPerformanceCapture", true, session.Performance.Generation);
                    if (string.IsNullOrEmpty(probeAck) || !probeAck.Contains("\"enabled\":true")) loadError = "The Ruffle performance probe did not start.";
                    performanceTimer.Start();
                    WebView2 browser = bridge.HostControl as WebView2;
                    if (browser == null || browser.CoreWebView2 == null)
                    {
                        failureStage = "Host callback probe";
                        loadError = "The Ruffle browser was unavailable for the callback probe.";
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(bridge.SelectedRenderer)) loadError = "The selected startup renderer was not observed.";
                        if (renderer == RuffleRendererPreference.Canvas && bridge.SelectedRenderer != "canvas") loadError = "The Canvas diagnostic did not initialize Canvas.";
                        if (forceWebGpuUnavailable && bridge.SelectedRenderer == "webgpu") loadError = "An unavailable preferred backend did not fall back.";
                        if (forceWebGpuUnavailable && (backendFixture == null || !backendFixture.IsCompleted || backendFixture.IsFaulted))
                            loadError = "The WebGPU-unavailable fixture script was not installed.";
                        var configTask = browser.ExecuteScriptAsync("JSON.stringify({renderer:grimoirePlayer.ruffle().loadedConfig.preferredRenderer,quality:grimoirePlayer.ruffle().loadedConfig.quality})");
                        Stopwatch configWait = Stopwatch.StartNew();
                        while (!configTask.IsCompleted && configWait.ElapsedMilliseconds < 5000) { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
                        if (!configTask.IsCompleted) throw new TimeoutException("The Ruffle load configuration was unavailable.");
                        string configJson = Newtonsoft.Json.JsonConvert.DeserializeObject<string>(configTask.GetAwaiter().GetResult());
                        var loaded = Newtonsoft.Json.Linq.JObject.Parse(configJson);
                        if (renderer != RuffleRendererPreference.Automatic && loaded.Value<string>("renderer") != bridge.DiagnosticOptions.RequestedRenderer)
                            loadError = "The preferred renderer was not passed to the Ruffle load API.";
                        if (quality != RuffleQualityPreference.Automatic && loaded.Value<string>("quality") != bridge.DiagnosticOptions.RequestedQuality)
                            loadError = "The requested quality was not passed to the Ruffle load API.";
                        Console.WriteLine("Ruffle diagnostics: requested=" + bridge.DiagnosticOptions.RequestedRenderer + "; selected=" + bridge.SelectedRenderer + "; quality=" + bridge.DiagnosticOptions.RequestedQuality);
                        browser.ExecuteScriptAsync(
                            "for(let i=0;i<96;i++)window.debug('notification-probe-'+i);window.debug('ruffle-reentry-probe');");
                    }
                }

                if (callbackProbeCompleted && performanceTimer.ElapsedMilliseconds >= 2200 && !performanceProbeCompleted)
                {
                    session.Performance.AcceptProbe(bridge.Call<string>("SetPerformanceCapture", false, session.Performance.Generation));
                    session.Performance.End();
                    var report = session.Performance.Snapshot();
                    if (notificationProbeCount != 96 || (directNotifications
                        ? report["metrics"]["NotificationBatchEntries"].Value<long>("sum") != 0 || report["metrics"]["NotificationDirectEntries"].Value<long>("sum") < 97
                        : report["metrics"]["NotificationBatchEntries"].Value<long>("sum") < 97 || report["metrics"]["NotificationBatches"].Value<long>("sum") > 8))
                        loadError = "The real page did not deliver a bounded ordered notification burst.";
                    if (report["metrics"]["StageUpdateIntervalMs"].Value<long>("count") == 0
                        || report["metrics"]["BrowserRafIntervalMs"].Value<long>("count") == 0
                        || report["metrics"]["BridgeRoundTripMs"].Value<long>("count") == 0)
                        loadError = "The Ruffle performance probe did not produce cadence and bridge counters.";
                    performanceProbeCompleted = true;
                }

                if ((progress >= ReadyProgress && callbackProbeCompleted && performanceProbeCompleted)
                    || loadError != null
                    || timeout.ElapsedMilliseconds >= TimeoutMilliseconds)
                    host.Close();
                else
                    timer.Start();
            };
            host.Shown += delegate
            {
                host.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        bridge.LoadMovie(File.ReadAllBytes(args[0]));
                    }
                    catch (Exception exception)
                    {
                        failureStage = "Initialization";
                        loadError = exception.Message;
                        host.Close();
                    }
                }));
            };
            workspace = new Panel
            {
                BackColor = System.Drawing.Color.Black,
                Dock = DockStyle.Fill,
                Visible = ClientSurfacePolicy.ShouldRenderClientSurface(
                    true,
                    false,
                    false,
                    bridge.Engine == GameEngineKind.Ruffle
                        && session.State == ClientSessionState.Initializing)
            };
            workspace.Controls.Add(bridge.HostControl);
            host.Controls.Add(workspace);
            timer.Start();
            Application.Run(host);
            timer.Stop();
            timer.Dispose();

            if (loadError != null)
            {
                throw new InvalidOperationException(
                    "Ruffle load failure at " + (failureStage ?? "unknown") + ": " + loadError);
            }
            if (progress < ReadyProgress)
                throw new TimeoutException("The Ruffle AQW bootstrap did not reach 100% within 60 seconds.");
            if (!callbackProbeCompleted)
                throw new TimeoutException("The live Ruffle host callback re-entry probe did not complete within 60 seconds.");
            if (session.LoadProgress < ReadyProgress || !session.IsReady)
                throw new InvalidOperationException("The live Ruffle completion callback did not ready its client session.");

            Console.WriteLine("PASS: Ruffle confirmed bootstrap mode, readiness, 30/60 FPS caps, re-entry and opt-in stage/browser/bridge counters.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            if (session != null)
                session.Dispose();
            else if (bridge != null)
                bridge.Dispose();
            if (workspace != null)
                workspace.Dispose();
            if (host != null)
                host.Dispose();
        }
    }
}

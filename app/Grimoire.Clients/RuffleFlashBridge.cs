using AxShockwaveFlashObjects;
using Grimoire.Networking;
using Grimoire.Tools;
using Grimoire.Utils;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Clients
{
    /// <summary>
    /// Ruffle/WebView2 implementation of the legacy synchronous game bridge.
    /// Every browser, loopback adapter, socket map, and callback stays owned by
    /// one ClientSession.
    /// </summary>
    public sealed class RuffleFlashBridge : IFlashBridge, IGameReadyBridge
    {
        private const int ScriptTimeoutMilliseconds = 15000;
        private const int MaximumBridgeFunctionCharacters = 128;
        private const int MaximumBridgeMessageCharacters = 4 * 1024 * 1024;
        private const int MaximumQueuedHostCallbacks = 4096;
        private const int PersistentLoopbackPortBase = 39280;
        private const string PersistentProfileDirectoryName = "PersistentProfile";

        private readonly WebView2 webView;
        private readonly IRuffleFrameHost sharedFrameHost;
        private readonly Control sharedHostControl;
        private readonly int ownerThreadId;
        private readonly RuffleServerMap serverMap = new RuffleServerMap();
        private readonly RuffleHostObject hostObject;
        private readonly string profileDirectory;
        private readonly bool deleteProfileOnDispose;
        private readonly string frameName;
        private readonly int preferredLoopbackPort;
        private readonly object callbackSync = new object();
        private readonly RuffleInvocationQueue invocations;
        private CancellationTokenRegistration invocationCancellation;
        private readonly Queue<QueuedHostCallback> callbackQueue = new Queue<QueuedHostCallback>();
        private long queuedCallbackCharacters;
        private Uri trustedDocumentUri;
        private ClientSession session;
        private RuffleLocalHost localHost;
        private IRuffleFrame sharedFrame;
        private bool navigationReady;
        private bool scriptInvocationInProgress;
        private bool callbackDrainScheduled;
        private bool callbackDrainInProgress;
        private readonly bool batchNotifications;
        private string notificationToken = Guid.NewGuid().ToString("N");
        private long nextNotificationSequence = 1;
        private bool notificationsNegotiated;
        private volatile bool notificationFaulted;
        private bool disposed;

        public RuffleFlashBridge()
            : this(null, Guid.NewGuid().ToString("N"), 0, true, null)
        {
        }

        public RuffleFlashBridge(
            IRuffleFrameHost sharedFrameHost,
            string storageKey,
            int storageSlot)
            : this(sharedFrameHost, storageKey, storageSlot, false, null)
        {
        }

        public RuffleFlashBridge(IRuffleFrameHost sharedFrameHost, string storageKey, int storageSlot,
            RuffleDiagnosticOptions diagnosticOptions)
            : this(sharedFrameHost, storageKey, storageSlot, false, diagnosticOptions)
        {
        }

        public RuffleFlashBridge(RuffleDiagnosticOptions diagnosticOptions)
            : this(null, Guid.NewGuid().ToString("N"), 0, true, diagnosticOptions)
        {
        }

        public RuffleDiagnosticOptions DiagnosticOptions { get; }
        public string SelectedRenderer { get; private set; }

        private RuffleFlashBridge(
            IRuffleFrameHost sharedFrameHost,
            string storageKey,
            int storageSlot,
            bool deleteProfileOnDispose,
            RuffleDiagnosticOptions diagnosticOptions)
        {
            DiagnosticOptions = diagnosticOptions ?? new RuffleDiagnosticOptions();
            batchNotifications = RuffleNotificationBatch.Enabled;
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            this.sharedFrameHost = sharedFrameHost;
            this.deleteProfileOnDispose = deleteProfileOnDispose;
            frameName = "grimoire-ruffle-" + Guid.NewGuid().ToString("N");
            preferredLoopbackPort = PersistentLoopbackPortBase + Math.Max(0, Math.Min(63, storageSlot));
            profileDirectory = deleteProfileOnDispose
                ? Path.Combine(AppPaths.RuffleWebViewDataDirectory, NormalizeStorageKey(storageKey))
                : Path.Combine(
                    AppPaths.RuffleWebViewDataDirectory,
                    PersistentProfileDirectoryName,
                    NormalizeStorageKey(storageKey));
            if (sharedFrameHost == null)
            {
                webView = new WebView2
                {
                    BackColor = System.Drawing.Color.Black,
                    DefaultBackgroundColor = System.Drawing.Color.Black,
                    Dock = DockStyle.Fill,
                    TabIndex = 0
                };
            }
            else
            {
                sharedHostControl = sharedFrameHost.InvocationControl
                    ?? throw new ArgumentException("The shared Ruffle host has no invocation control.", nameof(sharedFrameHost));
            }
            hostObject = new RuffleHostObject(this);
            invocations = new RuffleInvocationQueue(HostControl, exception => FailNotificationTransport(),
                depth => session?.Performance.Record(PerformanceMetric.BridgeInvocationQueueDepth, depth));
        }

        public GameEngineKind Engine => GameEngineKind.Ruffle;

        public AxShockwaveFlash Control => null;

        public Control HostControl => sharedFrameHost == null ? (Control)webView : sharedHostControl;

        public bool UsesSharedHost => sharedFrameHost != null;
        internal RuffleBackgroundPolicy BackgroundPolicy { get; } = new RuffleBackgroundPolicy();
        internal string AssetCacheMode => localHost?.AssetCacheEnabled == true ? "client-memory-experiment" : "disabled";
        internal string RuntimeVersion { get; private set; } = RuffleRuntimeCatalog.Selected.Version;
        internal string RuntimeCommit => RuffleRuntimeCatalog.Selected.Commit;
        internal string RuntimeArchiveSha256 => RuffleRuntimeCatalog.Selected.ArchiveSha256;

        public event Action<int> SwfLoadProgress;

        public bool IsGameReady { get; private set; }

        public event Action<GameBridgeStatus> GameReady;

        public event FlashBridgeCallHandler FlashCall;

        public event FlashBridgeErrorHandler FlashError;

        internal void BindSession(ClientSession value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            if (session != null && !ReferenceEquals(session, value))
                throw new InvalidOperationException("A Ruffle bridge cannot be moved to another client session.");
            session = value;
            invocationCancellation = session.LifetimeToken.Register(invocations.Dispose);
        }

        public void LoadMovie(byte[] swf)
        {
            if (swf == null || swf.Length == 0)
                throw new ArgumentException("The AQW client SWF is empty.", nameof(swf));
            ThrowIfDisposed();
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
                throw new InvalidOperationException("Ruffle must be initialized on its owning UI thread.");
            if (notificationFaulted || session?.IsDisposed == true || session?.LifetimeToken.IsCancellationRequested == true)
                throw new InvalidOperationException("A terminated Ruffle session must be replaced before loading another movie.");
            if (invocations.IsBusy)
                throw new InvalidOperationException("Ruffle cannot replace a movie while callbacks are pending.");

            string runtimeDirectory = Path.Combine(AppPaths.ApplicationDirectory, "Ruffle");
            string pagePath = Path.Combine(AppPaths.ApplicationDirectory, "Resources", "Ruffle", "index.html");
            string page = File.ReadAllText(pagePath);
            string runtimeFailure;
            if (RuffleEngineAvailability.TryGetFailure(out runtimeFailure)) throw new InvalidOperationException(runtimeFailure);
            RuntimeVersion = RuffleRuntimeCatalog.Selected.Version;
            page = page.Replace("__RUFFLE_VERSION__", JsonConvert.SerializeObject(RuntimeVersion));
            page = page.Replace("__RUFFLE_DIAGNOSTICS__", DiagnosticOptions.LoadOptionsJson());
            notificationToken = Guid.NewGuid().ToString("N");
            nextNotificationSequence = 1; notificationsNegotiated = notificationFaulted = false;
            ClearQueuedHostCallbacks();
            page = page.Replace("__NOTIFICATION_CONFIG__", new JObject {
                ["protocol"] = batchNotifications ? 1 : 0, ["token"] = notificationToken,
                ["maxEntries"] = RuffleNotificationBatch.MaximumEntries, ["targetChars"] = RuffleNotificationBatch.TargetCharacters,
                ["maxEntryChars"] = RuffleNotificationBatch.MaximumEntryCharacters }.ToString(Formatting.None));
            localHost = new RuffleLocalHost(
                runtimeDirectory,
                swf,
                page,
                serverMap,
                preferredLoopbackPort);
            localHost.Diagnostics = session?.Performance;
            trustedDocumentUri = new Uri(localHost.BaseUrl + "index.html");

            if (sharedFrameHost != null)
            {
                try
                {
                    sharedFrame = WaitForUiTask(
                        sharedFrameHost.AttachRuffleFrameAsync(
                            frameName,
                            session.Id.ToString("D"),
                            trustedDocumentUri,
                            hostObject),
                        ScriptTimeoutMilliseconds);
                    sharedFrame.Failed += SharedFrame_Failed;
                    return;
                }
                catch
                {
                    sharedFrameHost.DetachRuffleFrame(frameName);
                    localHost.Dispose();
                    localHost = null;
                    throw;
                }
            }

            Directory.CreateDirectory(profileDirectory);
            CoreWebView2Environment environment = WaitForUiTask(
                CoreWebView2Environment.CreateAsync(null, profileDirectory),
                ScriptTimeoutMilliseconds);
            WaitForUiTask(webView.EnsureCoreWebView2Async(environment), ScriptTimeoutMilliseconds);
            ConfigureBrowser();
            webView.CoreWebView2.AddHostObjectToScript("grimoire", hostObject);
            webView.NavigationCompleted += WebView_NavigationCompleted;
            webView.CoreWebView2.ProcessFailed += CoreWebView2_ProcessFailed;
            webView.CoreWebView2.Navigate(localHost.BaseUrl + "index.html");
        }

        private void SharedFrame_Failed(Exception exception)
        {
            navigationReady = false;
            HandleFailure(
                exception ?? new InvalidOperationException("The embedded Ruffle frame stopped unexpectedly."),
                "SharedFrame");
            if (session != null && !session.IsDisposed)
                session.MarkFaulted();
        }

        private void ConfigureBrowser()
        {
            CoreWebView2Settings settings = webView.CoreWebView2.Settings;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreDevToolsEnabled = false;
            settings.IsBuiltInErrorPageEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = false;
            webView.CoreWebView2.NavigationStarting += CoreWebView2_NavigationStarting;
            webView.CoreWebView2.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e)
            {
                e.Handled = true;
            };
            webView.CoreWebView2.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
            {
                e.State = CoreWebView2PermissionState.Deny;
            };
        }

        private void CoreWebView2_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (!IsTrustedTopLevelDocument(e.Uri))
                e.Cancel = true;
        }

        private bool IsTrustedTopLevelDocument(string value)
        {
            return trustedDocumentUri != null
                && Uri.TryCreate(value, UriKind.Absolute, out Uri candidate)
                && string.Equals(candidate.Scheme, trustedDocumentUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.Host, trustedDocumentUri.Host, StringComparison.OrdinalIgnoreCase)
                && candidate.Port == trustedDocumentUri.Port
                && string.Equals(candidate.AbsolutePath, trustedDocumentUri.AbsolutePath, StringComparison.Ordinal)
                && string.IsNullOrEmpty(candidate.Query)
                && string.IsNullOrEmpty(candidate.Fragment);
        }

        private void WebView_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            bool trustedSource = IsTrustedTopLevelDocument(webView.Source?.AbsoluteUri);
            if (e.IsSuccess && trustedSource)
            {
                navigationReady = true;
                return;
            }

            // A cancelled attempt to leave the tokenized local document must
            // not take an already-running client offline.
            if (navigationReady && trustedSource)
                return;

            navigationReady = false;
            if (!e.IsSuccess || !trustedSource)
                HandleFailure(new InvalidOperationException("The local Ruffle page could not be loaded."), "Navigation");
        }

        private void CoreWebView2_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            // Chromium restarts recoverable child processes such as the GPU,
            // utility, and plug-in processes. Treating those restarts as a
            // dead client hides an otherwise live Ruffle surface behind the
            // initialization-failed placeholder. Only loss of the browser or
            // a renderer that owns page state is terminal for this session.
            if (!IsFatalProcessFailure(e.ProcessFailedKind))
                return;

            navigationReady = false;
            HandleFailure(
                new InvalidOperationException(
                    "The Ruffle browser process stopped unexpectedly (" + e.ProcessFailedKind + ")."),
                "ProcessFailed");
            if (session != null && !session.IsDisposed)
                session.MarkFaulted();
        }

        internal static bool IsFatalProcessFailure(CoreWebView2ProcessFailedKind kind)
        {
            return kind == CoreWebView2ProcessFailedKind.BrowserProcessExited
                || kind == CoreWebView2ProcessFailedKind.RenderProcessExited
                || kind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited;
        }

        internal string Dispatch(string function, string argumentsJson)
        {
            if (notificationsNegotiated && RuffleNotificationBatch.IsNotification(function))
            {
                FailNotificationTransport();
                return null;
            }
            if (function != "performanceStats" && function != "ping" && function != "progress" && function != "rendererReady") session?.HotState.Invalidate();
            PerformanceCapture capture = session?.Performance;
            PerformanceStamp dispatchStamp = capture?.Stamp() ?? default(PerformanceStamp);
            capture?.Record(PerformanceMetric.HostMessageUtf16Chars, argumentsJson?.Length ?? 0);
            if (disposed || notificationFaulted || session?.IsDisposed == true
                || string.IsNullOrWhiteSpace(function)
                || function.Length > MaximumBridgeFunctionCharacters
                || (argumentsJson != null && argumentsJson.Length > MaximumBridgeMessageCharacters))
            {
                return null;
            }

            JArray arguments;
            try
            {
                arguments = string.IsNullOrWhiteSpace(argumentsJson)
                    ? new JArray()
                    : JArray.Parse(argumentsJson);
            }
            catch (JsonException exception)
            {
                HandleFailure(exception, function);
                return null;
            }

            IDisposable scope = session == null ? null : ClientSessionContext.Push(session);
            try
            {
                string first = arguments.Count == 0 || arguments[0].Type == JTokenType.Null
                    ? string.Empty
                    : arguments[0].Type == JTokenType.String
                        ? arguments[0].Value<string>()
                        : arguments[0].ToString(Formatting.None);
                if (RequiresDeferredHostCallback(function))
                {
                    object[] callbackArguments = arguments
                        .Select(argument => argument.ToObject<object>())
                        .ToArray();
                    QueueHostCallback(function, first, callbackArguments, argumentsJson?.Length ?? 0);
                    return null;
                }

                switch (function)
                {
                    case "progress":
                        if (int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int progress))
                        {
                            SwfLoadProgress?.Invoke(progress);
                            Flash.NotifySwfLoadProgress(progress);
                        }
                        return null;
                    case "performanceStats":
                        capture?.AcceptProbe(first);
                        return null;
                    case "rendererReady":
                        string renderer;
                        if (SelectedRenderer == null && RuffleDiagnosticOptions.TryReadRenderer(first, RuntimeVersion, out renderer))
                            SelectedRenderer = renderer;
                        return null;
                    case "modifyServers":
                        return serverMap.Rewrite(first.Trim());
                    case "bridgeReady":
                        navigationReady = true;
                        ScheduleHostCallbackDrain();
                        return null;
                    case "loadError":
                        HandleFailure(new InvalidOperationException(string.IsNullOrWhiteSpace(first)
                            ? "Ruffle reported a client loading error."
                            : first), function);
                        if (session != null && !session.IsDisposed && !session.IsReady)
                            session.MarkFaulted();
                        return null;
                    default:
                        return null;
                }
            }
            catch (Exception exception)
            {
                HandleFailure(exception, function);
                return null;
            }
            finally
            {
                capture?.Duration(PerformanceMetric.HostDispatchMs, dispatchStamp);
                scope?.Dispose();
            }
        }

        private void QueueHostCallback(string function, string firstArgument, object[] arguments, int characters)
        {
            lock (callbackSync)
            {
                if (disposed)
                    return;
                if (callbackQueue.Count >= MaximumQueuedHostCallbacks
                    || queuedCallbackCharacters + characters > RuffleNotificationBatch.MaximumQueueCharacters)
                {
                    session?.Performance.Record(PerformanceMetric.CallbackRejected, 1);
                    FailNotificationTransport();
                    throw new InvalidOperationException("Ruffle produced callbacks faster than Grimoire could safely process them.");
                }

                callbackQueue.Enqueue(new QueuedHostCallback(function, firstArgument, arguments, characters,
                    session?.Performance.Stamp() ?? default(PerformanceStamp)));
                session?.Performance.Record(PerformanceMetric.NotificationDirectEntries, 1);
                queuedCallbackCharacters += characters;
                SamplePerformanceQueue();
            }

            ScheduleHostCallbackDrain();
        }

        internal string NotificationMode => batchNotifications ? (notificationsNegotiated ? "batched-host-object-v1" : "unnegotiated") : "direct-host-object";

        internal string GetNotificationProtocol(string token)
        {
            if (disposed || notificationFaulted || !batchNotifications || token != notificationToken) return null;
            notificationsNegotiated = true;
            return "{\"protocol\":1,\"maxEntries\":32,\"targetChars\":65536,\"maxEntryChars\":4194304}";
        }

        internal string DispatchNotifications(string json)
        {
            PerformanceCapture capture = session?.Performance;
            PerformanceStamp stamp = capture?.Stamp() ?? default(PerformanceStamp);
            try
            {
                if (disposed || notificationFaulted || session?.IsDisposed == true || !notificationsNegotiated) return NotificationReply(false, 0);
                RuffleNotificationBatch batch;
                NotificationParseResult parsed = RuffleNotificationBatch.Parse(json, notificationToken, out batch);
                if (parsed != NotificationParseResult.Valid)
                {
                    capture?.Record(parsed == NotificationParseResult.Stale ? PerformanceMetric.NotificationStaleBatches : PerformanceMetric.NotificationRejectedBatches, 1);
                    return NotificationReply(false, 0);
                }
                Control dispatcher = sharedFrameHost == null ? (Control)webView : sharedHostControl;
                if (dispatcher.IsDisposed || !dispatcher.IsHandleCreated) { FailNotificationTransport(); return NotificationReply(false, 0); }
                // Materialize the same CLR argument shapes as the individual callback path.
                var callbacks = batch.Entries.Select(entry => new QueuedHostCallback(entry.Name, FirstArgument(entry.Arguments),
                    entry.Arguments.Select(value => value.ToObject<object>()).ToArray(), entry.ArgumentsJson.Length,
                    capture?.Stamp() ?? default(PerformanceStamp))).ToArray();
                lock (callbackSync)
                {
                    if (disposed || notificationFaulted) return NotificationReply(false, 0);
                    if (batch.First != nextNotificationSequence)
                    {
                        capture?.Record(PerformanceMetric.NotificationSequenceErrors, 1);
                        FailNotificationTransport(); return NotificationReply(false, 0);
                    }
                    if (callbackQueue.Count + callbacks.Length > MaximumQueuedHostCallbacks
                        || queuedCallbackCharacters + batch.Characters > RuffleNotificationBatch.MaximumQueueCharacters)
                    {
                        capture?.Record(PerformanceMetric.CallbackRejected, callbacks.Length);
                        FailNotificationTransport(); return NotificationReply(false, 0);
                    }
                    foreach (QueuedHostCallback callback in callbacks) callbackQueue.Enqueue(callback);
                    queuedCallbackCharacters += batch.Characters;
                    nextNotificationSequence = batch.Last + 1;
                    session?.HotState.Invalidate();
                    SamplePerformanceQueue();
                }
                capture?.Record(PerformanceMetric.NotificationBatches, 1);
                capture?.Record(PerformanceMetric.NotificationBatchEntries, callbacks.Length);
                capture?.Record(PerformanceMetric.NotificationBatchWireUtf16Chars, json.Length);
                capture?.Record(PerformanceMetric.NotificationBatchOldestWaitMs, batch.DelayMilliseconds);
                ScheduleHostCallbackDrain();
                return NotificationReply(true, batch.Last);
            }
            catch (Exception)
            {
                capture?.Record(PerformanceMetric.NotificationRejectedBatches, 1);
                FailNotificationTransport();
                return NotificationReply(false, 0);
            }
            finally { capture?.Duration(PerformanceMetric.NotificationBatchAdmissionMs, stamp); }
        }

        private static string FirstArgument(JArray arguments) => arguments.Count == 0 || arguments[0].Type == JTokenType.Null
            ? string.Empty : arguments[0].Type == JTokenType.String ? arguments[0].Value<string>() : arguments[0].ToString(Formatting.None);
        private static string NotificationReply(bool accepted, long through) => new JObject {
            ["protocol"] = 1, ["accepted"] = accepted, ["through"] = through }.ToString(Formatting.None);

        internal void ReportNotificationFailure(string token)
        {
            if (token == notificationToken) FailNotificationTransport();
        }

        private void FailNotificationTransport()
        {
            if (disposed || notificationFaulted) return;
            notificationFaulted = true; navigationReady = IsGameReady = false;
            invocations.Dispose();
            string failedToken = notificationToken;
            lock (callbackSync) session?.Performance.Record(PerformanceMetric.NotificationDiscardedOnFault, callbackQueue.Count);
            ClearQueuedHostCallbacks();
            session?.HotState.Invalidate();
            Control dispatcher = sharedFrameHost == null ? (Control)webView : sharedHostControl;
            try
            {
                dispatcher.BeginInvoke(new Action(() => {
                    if (disposed || session?.IsDisposed == true || notificationToken != failedToken || !notificationFaulted) return;
                    try
                    {
                        const string stop = "if(typeof window.grimoireCloseNotifications==='function')window.grimoireCloseNotifications();";
                        Task signal = sharedFrameHost == null ? webView?.CoreWebView2?.ExecuteScriptAsync(stop) : sharedFrame?.ExecuteScriptAsync(stop);
                        signal?.ContinueWith(failed => { var observed = failed.Exception; }, CancellationToken.None,
                            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    }
                    catch (Exception) { /* Closing the page is best effort; owned work must still be cancelled. */ }
                    using (session == null ? null : ClientSessionContext.Push(session))
                    {
                        try { session?.MarkNotificationTransportFaulted(); }
                        catch (Exception) { /* Failure remains terminal even if an extension's cancellation observer throws. */ }
                        finally { HandleFailure(new InvalidOperationException("Ruffle bridge delivery stopped because its bounded ordered transport could not continue."), "NotificationTransport"); }
                    }
                }));
            }
            catch (InvalidOperationException) { /* The owning surface is already closing. */ }
        }

        private void ScheduleHostCallbackDrain(bool yieldToMessageLoop = false)
        {
            lock (callbackSync)
            {
                if (disposed || callbackQueue.Count == 0 || callbackDrainScheduled || callbackDrainInProgress)
                    return;
                callbackDrainScheduled = true;
            }

            Control dispatcher = sharedFrameHost == null ? (Control)webView : sharedHostControl;
            if (!dispatcher.IsHandleCreated || dispatcher.IsDisposed)
            {
                ClearQueuedHostCallbacks();
                return;
            }

            try
            {
                // A WebView host-object call blocks Ruffle's JavaScript stack
                // until Dispatch returns. Packet handlers can synchronously
                // call back into ActionScript, so running them in that stack
                // deadlocks at the first server login response. Posting one
                // ordered drain lets the host call return before any handler
                // is allowed to invoke Ruffle again.
                if (!yieldToMessageLoop)
                {
                    dispatcher.BeginInvoke(new Action(DrainHostCallbacks));
                    return;
                }

                // Posting another BeginInvoke while WinForms is already draining
                // posted callbacks can keep Application.DoEvents/message dispatch
                // inside the same work chain. Delay the continuation by one tick
                // so paint, input, and synchronous Control.Invoke work can run.
                Task.Delay(1).ContinueWith(
                    delegate
                    {
                        if (disposed)
                            return;
                        try
                        {
                            dispatcher.BeginInvoke(new Action(DrainHostCallbacks));
                        }
                        catch (InvalidOperationException)
                        {
                            ClearQueuedHostCallbacks();
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            catch (InvalidOperationException)
            {
                ClearQueuedHostCallbacks();
            }
        }

        private void DrainHostCallbacks()
        {
            lock (callbackSync)
            {
                callbackDrainScheduled = false;
                if (scriptInvocationInProgress || callbackDrainInProgress) return;
                callbackDrainInProgress = true;
            }
            try
            {
                using (GameBridgeOperationContext.Push(CancellationToken.None, session)) DrainHostCallbacksCore();
            }
            finally
            {
                lock (callbackSync) callbackDrainInProgress = false;
                ScheduleHostCallbackDrain(true);
            }
        }

        private void DrainHostCallbacksCore()
        {
            bool foreground = BackgroundPolicy.IsForeground;
            int maximumCallbacks = BackgroundPolicy.MaximumCallbacks;
            int maximumMilliseconds = BackgroundPolicy.MaximumMilliseconds;
            session?.Performance.Record(foreground ? PerformanceMetric.ForegroundCallbackTurns : PerformanceMetric.BackgroundCallbackTurns, 1);
            Stopwatch timeSlice = Stopwatch.StartNew();
            int processed = 0;
            while (true)
            {
                QueuedHostCallback callback;
                lock (callbackSync)
                {
                    if (disposed || callbackQueue.Count == 0)
                    {
                        callbackQueue.Clear();
                        return;
                    }
                    callback = callbackQueue.Dequeue();
                    session?.HotState.Invalidate();
                    queuedCallbackCharacters -= callback.Characters;
                    SamplePerformanceQueue();
                }

                session?.Performance.Duration(PerformanceMetric.CallbackWaitMs, callback.Enqueued);
                PerformanceStamp handlerStamp = session?.Performance.Stamp() ?? default(PerformanceStamp);
                IDisposable scope = session == null ? null : ClientSessionContext.Push(session);
                try
                {
                    if (callback.Function == "gameReady")
                    {
                        GameBridgeStatus status;
                        if (!GameBridgeStatus.TryParse(callback.FirstArgument, out status)
                            || !status.IsRuffle || !status.ByteLoaded)
                        {
                            FailNotificationTransport();
                            throw new InvalidOperationException("The Ruffle bootstrap did not acknowledge its expected host mode.");
                        }
                        if (!IsGameReady && (session == null || session.State == ClientSessionState.Initializing))
                        {
                            IsGameReady = true;
                            GameReady?.Invoke(status);
                        }
                    }
                    else
                    {
                        FlashCall?.Invoke(null, callback.Function, callback.Arguments);
                        Flash.NotifyFlashCall(null, callback.Function, callback.Arguments);
                        Proxy.Instance?.LogPackets(callback.Function, callback.FirstArgument);
                    }
                }
                catch (Exception exception)
                {
                    HandleFailure(exception, callback.Function);
                }
                finally
                {
                    session?.Performance.Duration(PerformanceMetric.CallbackHandlerMs, handlerStamp);
                    scope?.Dispose();
                }

                processed++;
                if (processed >= maximumCallbacks
                    || timeSlice.ElapsedMilliseconds >= maximumMilliseconds)
                {
                    session?.Performance.Record(PerformanceMetric.CallbackSchedulingYields, 1);
                    // Login and room transitions can enqueue hundreds of packets
                    // at once. Yield between bounded slices so WinForms can paint
                    // and synchronous game/options calls can run without changing
                    // callback order or moving packet handlers off the UI thread.
                    ScheduleHostCallbackDrain(true);
                    return;
                }
            }
        }

        private void ClearQueuedHostCallbacks()
        {
            lock (callbackSync)
            {
                callbackQueue.Clear();
                queuedCallbackCharacters = 0;
                SamplePerformanceQueue();
                callbackDrainScheduled = false;
            }
        }

        internal void SamplePerformanceQueue()
        {
            if (session?.Performance.Enabled != true) return;
            lock (callbackSync)
            {
                if (callbackQueue.Count != 0 && callbackQueue.Peek().Enqueued.Ticks == 0)
                    session.Performance.Record(PerformanceMetric.CallbackUntimedHeadSamples, 1);
                session.Performance.CallbackQueue(callbackQueue.Count, queuedCallbackCharacters,
                    callbackQueue.Count == 0 ? 0 : session.Performance.Age(callbackQueue.Peek().Enqueued));
            }
        }

        internal string DiagnosticBrowserVersion => (sharedFrameHost == null ? webView?.CoreWebView2 : (sharedHostControl as WebView2)?.CoreWebView2)?.Environment.BrowserVersionString;

        internal int[] DiagnosticBrowserProcessIds()
        {
            try
            {
                CoreWebView2 core = sharedFrameHost == null ? webView?.CoreWebView2 : (sharedHostControl as WebView2)?.CoreWebView2;
                return core == null ? Array.Empty<int>() : core.Environment.GetProcessInfos().Take(64).Select(info => info.ProcessId).ToArray();
            }
            catch (Exception) { session?.Performance.Record(PerformanceMetric.BrowserProcessSamplesUnavailable, 1); return Array.Empty<int>(); }
        }

        internal static bool RequiresDeferredHostCallback(string function)
        {
            return !string.Equals(function, "performanceStats", StringComparison.Ordinal)
                && !string.Equals(function, "rendererReady", StringComparison.Ordinal)
                && !string.Equals(function, "progress", StringComparison.Ordinal)
                && !string.Equals(function, "modifyServers", StringComparison.Ordinal)
                && !string.Equals(function, "bridgeReady", StringComparison.Ordinal)
                && !string.Equals(function, "loadError", StringComparison.Ordinal);
        }

        public T Call<T>(string function, params object[] args)
        {
            PerformanceStamp total = session?.Performance.CallStamp(function) ?? default(PerformanceStamp);
            try
            {
                JToken value = Invoke(function, args);
                if (value == null || value.Type == JTokenType.Null)
                    return default(T);
                return (T)ConvertDirectResult(value, typeof(T));
            }
            catch (OperationCanceledException) { return default(T); }
            catch (Exception exception)
            {
                HandleFailure(exception, function, args);
                return default(T);
            }
            finally { session?.Performance.Duration(PerformanceMetric.BridgeRoundTripMs, total); }
        }

        public object Call(string function, Type resultType, params object[] args)
        {
            if (resultType == null)
                throw new ArgumentNullException(nameof(resultType));
            PerformanceStamp total = session?.Performance.CallStamp(function) ?? default(PerformanceStamp);
            try
            {
                JToken value = Invoke(function, args);
                return ConvertDirectResult(value, resultType);
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception exception)
            {
                HandleFailure(exception, function, args);
                return null;
            }
            finally { session?.Performance.Duration(PerformanceMetric.BridgeRoundTripMs, total); }
        }

        public T CallWithStringArguments<T>(string function, params string[] args)
        {
            PerformanceStamp total = session?.Performance.CallStamp(function) ?? default(PerformanceStamp);
            try
            {
                JToken value = Invoke(function, args?.Cast<object>().ToArray());
                if (value == null || value.Type == JTokenType.Null)
                    return default(T);
                return (T)ConvertSerializedResult(value, typeof(T));
            }
            catch (OperationCanceledException) { return default(T); }
            catch (Exception exception)
            {
                HandleFailure(exception, function, args?.Cast<object>().ToArray() ?? Array.Empty<object>());
                return default(T);
            }
            finally { session?.Performance.Duration(PerformanceMetric.BridgeRoundTripMs, total); }
        }

        public string CallString(string function, params object[] args)
        {
            return Call<string>(function, args);
        }

        public string CallGameFunction(string path, params object[] args)
        {
            if (args == null || args.Length == 0)
                return CallWithStringArguments<string>("callGameFunction0", path);
            object[] callArguments = new object[args.Length + 1];
            callArguments[0] = path;
            Array.Copy(args, 0, callArguments, 1, args.Length);
            return Call<string>("callGameFunction", callArguments);
        }

        public string GetGameObject(string path)
        {
            return CallWithStringArguments<string>("getGameObject", path);
        }

        public string GetGameObjectStatic(string path)
        {
            return CallWithStringArguments<string>("getGameObjectS", path);
        }

        public T GetGameObject<T>(string path, T defaultValue = default(T))
        {
            try
            {
                return JsonConvert.DeserializeObject<T>(GetGameObject(path));
            }
            catch
            {
                return defaultValue;
            }
        }

        public void SetGameObject(string path, object value)
        {
            Call<object>("setGameObject", path, value);
        }

        internal static object ConvertDirectResult(JToken value, Type resultType)
        {
            if (resultType == null)
                throw new ArgumentNullException(nameof(resultType));
            return value == null || value.Type == JTokenType.Null
                ? null
                : value.ToObject(resultType);
        }

        internal static object ConvertSerializedResult(JToken value, Type resultType)
        {
            if (resultType == null)
                throw new ArgumentNullException(nameof(resultType));
            if (value == null || value.Type == JTokenType.Null)
                return null;
            string serialized = value.Type == JTokenType.String
                ? value.Value<string>()
                : value.ToString(Formatting.None);
            return JsonConvert.DeserializeObject(serialized, resultType);
        }

        private JToken Invoke(string function, object[] args)
        {
            return InvokeCore(function, args, session?.Performance);
        }

        private JToken InvokeCore(string function, object[] args, PerformanceCapture capture)
        {
            PerformanceStamp waiting = capture?.Stamp() ?? default(PerformanceStamp);
            try
            {
                Task<JToken> operation = InvokeAsync(function, args, GameBridgeOperationContext.ForSession(session), capture);
                // Only legacy UI callers retain the pumping compatibility wait.
                return Thread.CurrentThread.ManagedThreadId == ownerThreadId
                    ? WaitForUiTask(operation, ScriptTimeoutMilliseconds + 1000)
                    : operation.GetAwaiter().GetResult();
            }
            finally { capture?.Duration(PerformanceMetric.BridgeCompatibilityWaitMs, waiting); }
        }

        internal async Task<T> CallAsync<T>(string function, CancellationToken cancellation, bool serialized, params object[] args)
        {
            PerformanceCapture capture = session?.Performance;
            PerformanceStamp total = capture?.CallStamp(function) ?? default(PerformanceStamp);
            capture?.Record(PerformanceMetric.BridgeAsyncCalls, 1);
            try
            {
                JToken value = await InvokeAsync(function, args, cancellation, capture).ConfigureAwait(false);
                return value == null || value.Type == JTokenType.Null ? default(T)
                    : (T)(serialized ? ConvertSerializedResult(value, typeof(T)) : ConvertDirectResult(value, typeof(T)));
            }
            finally { capture?.Duration(PerformanceMetric.BridgeRoundTripMs, total); }
        }

        private void ValidateInvocation()
        {
            ThrowIfDisposed();
            if (notificationFaulted) throw new InvalidOperationException("Ruffle bridge transport is faulted.");
            if (!navigationReady || !IsGameReady || session?.LifetimeToken.IsCancellationRequested == true)
                throw new InvalidOperationException("Ruffle is not ready yet.");
        }

        private async Task<JToken> InvokeAsync(string function, object[] args, CancellationToken cancellation, PerformanceCapture capture)
        {
            cancellation.ThrowIfCancellationRequested();
            ValidateInvocation();
            if (string.IsNullOrWhiteSpace(function) || function.Length > MaximumBridgeFunctionCharacters)
                throw new ArgumentException("A game callback name is required.", nameof(function));
            // Freeze arguments before admission so queued calls cannot observe a newer run's values.
            string envelope = JsonConvert.SerializeObject(new { name = function, args = args ?? Array.Empty<object>() });
            if (envelope.Length > MaximumBridgeMessageCharacters)
                throw new InvalidOperationException("The Ruffle game callback exceeded the safety limit.");
            string script = "window.grimoireInvoke(" + JsonConvert.SerializeObject(envelope) + ");";
            PerformanceStamp queued = capture?.Stamp() ?? default(PerformanceStamp), execution = default(PerformanceStamp);
            string encoded = await invocations.Enqueue(script.Length, () =>
            {
                cancellation.ThrowIfCancellationRequested(); ValidateInvocation();
                if (!HotStateCoordinator.IsScalarRead(function, args)) session?.HotState.Invalidate();
                capture?.Duration(PerformanceMetric.BridgeUiWaitMs, queued);
                scriptInvocationInProgress = true; execution = capture?.Stamp() ?? default(PerformanceStamp);
                capture?.Record(PerformanceMetric.BridgeRequestUtf16Chars, envelope.Length);
                return sharedFrameHost == null ? webView.ExecuteScriptAsync(script) : sharedFrame.ExecuteScriptAsync(script);
            }, () =>
            {
                capture?.Duration(PerformanceMetric.BridgeExecuteMs, execution);
                scriptInvocationInProgress = false;
                ScheduleHostCallbackDrain();
            }, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            ValidateInvocation();
            capture?.Record(PerformanceMetric.BridgeResponseUtf16Chars, encoded?.Length ?? 0);
            if (encoded == null || encoded.Length > MaximumBridgeMessageCharacters)
                throw new InvalidOperationException("The Ruffle game response exceeded the safety limit.");
            string responseText = JsonConvert.DeserializeObject<string>(encoded);
            if (responseText == null || responseText.Length > MaximumBridgeMessageCharacters)
                throw new InvalidOperationException("The Ruffle game response exceeded the safety limit.");
            JObject response = JObject.Parse(responseText);
            if (response["ok"]?.Value<bool>() != true)
                throw new InvalidOperationException("The Ruffle game callback failed.");
            return response["value"];
        }

        private static T WaitForUiTask<T>(Task<T> task, int timeoutMilliseconds)
        {
            Stopwatch timer = Stopwatch.StartNew();
            while (!task.IsCompleted && timer.ElapsedMilliseconds < timeoutMilliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            if (!task.IsCompleted)
                throw new TimeoutException("Ruffle did not respond before the safety timeout.");
            return task.GetAwaiter().GetResult();
        }

        private static void WaitForUiTask(Task task, int timeoutMilliseconds)
        {
            Stopwatch timer = Stopwatch.StartNew();
            while (!task.IsCompleted && timer.ElapsedMilliseconds < timeoutMilliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            if (!task.IsCompleted)
                throw new TimeoutException("Ruffle did not initialize before the safety timeout.");
            task.GetAwaiter().GetResult();
        }

        private void HandleFailure(Exception exception, string function, params object[] args)
        {
            session?.Performance.Record(PerformanceMetric.BridgeFailures, 1);
            if (exception is TimeoutException) session?.Performance.Record(PerformanceMetric.BridgeTimeouts, 1);
            FlashError?.Invoke(null, exception, function, args);
            Flash.NotifyFlashError(null, exception, function, args);
            StartupDiagnostics.RecordException("Ruffle engine", exception, false);
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(RuffleFlashBridge));
        }

        private static string NormalizeStorageKey(string value)
        {
            string candidate = string.IsNullOrWhiteSpace(value) ? "Default" : value.Trim();
            char[] normalized = candidate
                .Take(40)
                .Select(character => char.IsLetterOrDigit(character) || character == '-' || character == '_'
                    ? character
                    : '-')
                .ToArray();
            string result = new string(normalized).Trim('-');
            return string.IsNullOrWhiteSpace(result) ? "Default" : result;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
                throw new InvalidOperationException("Ruffle must be disposed on its owning UI thread.");

            disposed = true;
            invocations.Dispose();
            invocationCancellation.Dispose();
            IsGameReady = false;
            navigationReady = false;
            ClearQueuedHostCallbacks();
            localHost?.Dispose();
            localHost = null;
            if (sharedFrame != null)
            {
                sharedFrame.Failed -= SharedFrame_Failed;
                sharedFrame.Dispose();
                sharedFrame = null;
            }
            else if (sharedFrameHost != null)
            {
                sharedFrameHost.DetachRuffleFrame(frameName);
            }
            if (webView != null)
            {
                if (webView.CoreWebView2 != null)
                {
                    webView.CoreWebView2.NavigationStarting -= CoreWebView2_NavigationStarting;
                    webView.CoreWebView2.ProcessFailed -= CoreWebView2_ProcessFailed;
                    try
                    {
                        webView.CoreWebView2.RemoveHostObjectFromScript("grimoire");
                    }
                    catch
                    {
                    }
                }
                webView.NavigationCompleted -= WebView_NavigationCompleted;
                webView.Dispose();
            }
            TryDeleteProfileDirectory();
            SwfLoadProgress = null;
            GameReady = null;
            FlashCall = null;
            FlashError = null;
        }

        private void TryDeleteProfileDirectory()
        {
            if (!deleteProfileOnDispose)
                return;
            try
            {
                string root = Path.GetFullPath(AppPaths.RuffleWebViewDataDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string target = Path.GetFullPath(profileDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase))
                    return;
                if (Directory.Exists(target))
                    Directory.Delete(target, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private sealed class QueuedHostCallback
        {
            public QueuedHostCallback(string function, string firstArgument, object[] arguments, int characters, PerformanceStamp enqueued)
            {
                Function = function;
                FirstArgument = firstArgument;
                Arguments = arguments ?? Array.Empty<object>();
                Characters = characters;
                Enqueued = enqueued;
            }

            public string Function { get; }

            public string FirstArgument { get; }

            public object[] Arguments { get; }
            public int Characters { get; }
            public PerformanceStamp Enqueued { get; }
        }

        [ComVisible(true)]
        [ClassInterface(ClassInterfaceType.AutoDual)]
        public sealed class RuffleHostObject
        {
            private readonly RuffleFlashBridge bridge;

            internal RuffleHostObject(RuffleFlashBridge bridge)
            {
                this.bridge = bridge;
            }

            public string Dispatch(string function, string argumentsJson)
            {
                return bridge.Dispatch(function, argumentsJson);
            }

            public string GetNotificationProtocol(string token) { return bridge.GetNotificationProtocol(token); }
            public string DispatchNotifications(string envelope) { return bridge.DispatchNotifications(envelope); }
            public void ReportNotificationFailure(string token) { bridge.ReportNotificationFailure(token); }
        }
    }
}

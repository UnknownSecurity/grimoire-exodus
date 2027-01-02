using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using System.Text.RegularExpressions;

namespace Grimoire.Clients
{
    public sealed class PerformanceCaptureOptions
    {
        public int WarmupSeconds { get; private set; } = 60;
        public int DurationSeconds { get; private set; } = 120;
        public string Scenario { get; private set; } = "unspecified";
        public static PerformanceCaptureOptions Parse(string[] arguments)
        {
            if (arguments == null || !arguments.Contains("--performance-capture")) return null;
            PerformanceCaptureOptions result = new PerformanceCaptureOptions();
            foreach (string argument in arguments)
            {
                int value;
                if (argument.StartsWith("--performance-warmup-seconds=", StringComparison.Ordinal))
                { if (!int.TryParse(argument.Substring(29), out value) || value < 0 || value > 600) throw new ArgumentException("Performance warmup must be 0–600 seconds."); result.WarmupSeconds = value; }
                if (argument.StartsWith("--performance-duration-seconds=", StringComparison.Ordinal))
                { if (!int.TryParse(argument.Substring(31), out value) || value < 5 || value > 600) throw new ArgumentException("Performance duration must be 5–600 seconds."); result.DurationSeconds = value; }
                if (argument.StartsWith("--performance-scenario=", StringComparison.Ordinal))
                {
                    string scenario = argument.Substring(23);
                    if (!new[] { "solo", "moderate", "crowded", "synthetic" }.Contains(scenario)) throw new ArgumentException("Performance scenario must be solo, moderate, crowded or synthetic.");
                    result.Scenario = scenario;
                }
            }
            return result;
        }
    }

    /// <summary>One explicitly armed session per launch. Never switches to another client.</summary>
    internal sealed class PerformanceCaptureController : IDisposable
    {
        private static PerformanceCaptureOptions options;
        private static int claimed;
        private readonly ClientSession session;
        private readonly PerformanceCaptureOptions settings;
        private readonly Action<JObject> reportSink;
        private readonly System.Windows.Forms.Timer timer;
        private readonly Stopwatch warmup = Stopwatch.StartNew();
        private readonly Dictionary<int, double> browserCpu = new Dictionary<int, double>();
        private readonly int[] initialGc = new int[3];
        private double hostCpu;
        private long heartbeat;
        private bool collecting, stopped, ticking;
        private JObject metadata;
        internal static void Configure(string[] arguments) { options = PerformanceCaptureOptions.Parse(arguments); claimed = 0; }

        internal static PerformanceCaptureController TryArm(ClientSession session)
        {
            if (options == null || session.IsDisposed || !session.IsReady || !session.GameState.IsLoggedIn) return null;
            Control host = session.FlashBridge.HostControl;
            if (host != null && host.InvokeRequired)
            {
                try { host.BeginInvoke(new Action(session.TryArmPerformanceCapture)); } catch (InvalidOperationException) { }
                return null;
            }
            if (Interlocked.CompareExchange(ref claimed, 1, 0) != 0) return null;
            return new PerformanceCaptureController(session, options);
        }

        private PerformanceCaptureController(ClientSession session, PerformanceCaptureOptions settings, Action<JObject> reportSink = null)
        {
            this.session = session; this.settings = settings;
            this.reportSink = reportSink ?? (report => SaveReport(report, AppPaths.PerformanceReportsDirectory));
            timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += Tick;
            timer.Start();
        }

        private void Tick(object sender, EventArgs e)
        {
            if (stopped || ticking) return;
            ticking = true; timer.Stop();
            try
            {
                if (session.IsDisposed || !session.IsReady || !session.GameState.IsLoggedIn) { Stop("session-ended"); return; }
                if (!collecting)
                {
                    if (warmup.Elapsed.TotalSeconds < settings.WarmupSeconds) return;
                    metadata = BuildMetadata();
                    for (int i = 0; i < 3; i++) initialGc[i] = GC.CollectionCount(i);
                    using (Process process = Process.GetCurrentProcess()) hostCpu = process.TotalProcessorTime.TotalMilliseconds;
                    session.Performance.Begin();
                    PerformanceCapture.ActiveShellCapture = session.Performance;
                    collecting = true;
                    heartbeat = Stopwatch.GetTimestamp();
                    // Instrumentation is additive; it never changes visibility, animations or the cap.
                    string response = session.FlashBridge.Call<string>("SetPerformanceCapture", true, session.Performance.Generation);
                    JObject acknowledgement = string.IsNullOrEmpty(response) ? null : JObject.Parse(response);
                    if (acknowledgement?.Value<bool>("enabled") != true || acknowledgement.Value<int>("generation") != session.Performance.Generation)
                        throw new InvalidOperationException("The performance probe did not acknowledge its capture window.");
                }
                else
                {
                    double elapsed = (Stopwatch.GetTimestamp() - heartbeat) * 1000.0 / Stopwatch.Frequency;
                    session.Performance.Record(PerformanceMetric.UiHeartbeatDelayMs, Math.Max(0, elapsed - 1000));
                    heartbeat = Stopwatch.GetTimestamp();
                    SampleProcesses();
                    if (session.OptionState.DisableAnimations) session.Performance.Record(PerformanceMetric.AnimationsOffBatches, 1);
                    if (session.OptionState.HidePlayers || session.OptionState.LagKiller) session.Performance.Record(PerformanceMetric.HiddenAvatarBatches, 1);
                    if (session.Performance.ElapsedMilliseconds >= settings.DurationSeconds * 1000.0) Stop("completed");
                }
            }
            catch (Exception) { Stop("diagnostic-failure"); }
            finally { ticking = false; if (!stopped) timer.Start(); }
        }

        private JObject BuildMetadata()
        {
            string bootstrapHash = HashFile(Path.Combine(AppPaths.ApplicationDirectory, "grimoire-exodus.swf"));
            RuffleFlashBridge ruffle = session.FlashBridge as RuffleFlashBridge;
            System.Drawing.Rectangle bounds = Grimoire.UI.Root.Instance?.PerformanceGameBounds(session) ?? System.Drawing.Rectangle.Empty;
            int clients = Grimoire.UI.Root.Instance?.ClientSessions?.Sessions.Count ?? 0;
            return new JObject
            {
                ["applicationVersion"] = typeof(ClientSession).Assembly.GetName().Version.ToString(),
                ["applicationSha256"] = HashFile(typeof(ClientSession).Assembly.Location),
                ["bootstrapSha256"] = bootstrapHash, ["engine"] = session.FlashBridge.Engine.ToString(),
                ["host"] = session.FlashBridge is NativeRuffleFlashBridge ? "NativeRuffleDll" : ruffle == null ? "ActiveX" : ruffle.UsesSharedHost ? "SharedWebView2Frame" : "StandaloneWebView2",
                ["rufflePackage"] = ruffle?.RuntimeVersion, ["ruffleCommit"] = ruffle?.RuntimeCommit,
                ["ruffleArchiveSha256"] = ruffle?.RuntimeArchiveSha256, ["webView2Version"] = ruffle?.DiagnosticBrowserVersion,
                ["notificationMode"] = ruffle?.NotificationMode,
                ["assetTransport"] = ruffle == null ? null : "bounded-stream-v1",
                ["publicAssetCache"] = ruffle?.AssetCacheMode,
                ["assetStreamBufferBytes"] = RuffleAssetStreaming.BufferBytes,
                ["publicAssetCacheClientMaxBytes"] = RuffleAssetCache.MaximumClientBytes,
                ["publicAssetCacheProcessMaxBytes"] = RuffleAssetCache.MaximumProcessBytes,
                ["publicAssetCacheMaxFreshSeconds"] = RuffleAssetCache.MaximumFreshSeconds,
                ["callbackScheduling"] = ruffle == null ? null : "foreground-background-v1",
                ["foregroundCallbackMaxEntries"] = RuffleBackgroundPolicy.ForegroundCallbacks,
                ["backgroundCallbackMaxEntries"] = RuffleBackgroundPolicy.BackgroundCallbacks,
                ["foregroundCallbackSliceMs"] = RuffleBackgroundPolicy.ForegroundMilliseconds,
                ["backgroundCallbackSliceMs"] = RuffleBackgroundPolicy.BackgroundMilliseconds,
                ["notificationBatchMaxEntries"] = RuffleNotificationBatch.MaximumEntries,
                ["notificationQueueMaxCharacters"] = RuffleNotificationBatch.MaximumQueueCharacters,
                ["requestedRenderer"] = ruffle?.DiagnosticOptions.RequestedRenderer,
                ["requestedQuality"] = ruffle?.DiagnosticOptions.RequestedQuality,
                ["selectedRenderer"] = ruffle?.SelectedRenderer,
                ["rendererVerification"] = ruffle == null ? "not-applicable" : ruffle.SelectedRenderer == null
                    ? "unavailable-external-trace-required" : "ruffle-" + ruffle.RuntimeVersion + "-startup-announcement",
                ["rendererFallback"] = ruffle?.SelectedRenderer == null || ruffle.DiagnosticOptions.Renderer == RuffleRendererPreference.Automatic
                    ? JValue.CreateNull() : new JValue(ruffle.SelectedRenderer != ruffle.DiagnosticOptions.RequestedRenderer),
                ["gameViewportWidthMin"] = bounds.Width, ["gameViewportWidthMax"] = bounds.Width,
                ["gameViewportHeightMin"] = bounds.Height, ["gameViewportHeightMax"] = bounds.Height,
                ["clientCountMin"] = clients, ["clientCountMax"] = clients,
                ["nativeDpiAtStart"] = session.FlashBridge.HostControl?.DeviceDpi ?? 0,
                ["capabilities"] = new JObject { ["stageCadence"] = true, ["browserRaf"] = ruffle != null, ["callbackQueue"] = ruffle != null, ["assetAndSocketAdapter"] = ruffle != null },
                ["scenario"] = settings.Scenario, ["warmupSeconds"] = settings.WarmupSeconds, ["requestedWindowSeconds"] = settings.DurationSeconds,
                ["requestedStageCapAtStart"] = session.OptionState.UseCustomFrameRate ? new JValue(session.OptionState.DesiredFramesPerSecond) : JValue.CreateNull(),
                ["lastAcknowledgedStageCapAtStart"] = session.OptionState.EffectiveFramesPerSecond.HasValue ? new JValue(session.OptionState.EffectiveFramesPerSecond.Value) : JValue.CreateNull(),
                ["hostProcessScope"] = "whole-application", ["browserProcessScope"] = "whole-associated-environment-may-be-shared",
                ["gpuTiming"] = "not-measured", ["presentedFrameTiming"] = "not-measured", ["inputLatency"] = "not-measured",
                ["packetCaptureEnabled"] = session.PacketDispatcher != null && (session.PacketDispatcher._catchAllPackets || session.PacketDispatcher._catchXtPackets),
                ["hotStateProtocol"] = session.BootstrapStatus?.HotStateProtocol ?? 0,
                ["scopedHotStateReads"] = ruffle != null && session.BootstrapStatus?.HotStateProtocol == 1,
                ["snapshotMaxAgeMs"] = 100, ["optionCoalescingWindowMs"] = 100
            };
        }

        private static string HashFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private void SampleProcesses()
        {
            Grimoire.UI.Root root = Grimoire.UI.Root.Instance;
            if (root != null)
            {
                System.Drawing.Rectangle bounds = root.PerformanceGameBounds(session);
                int clients = root.ClientSessions?.Sessions.Count ?? 0;
                metadata["clientCountMin"] = Math.Min(metadata.Value<int>("clientCountMin"), clients);
                metadata["clientCountMax"] = Math.Max(metadata.Value<int>("clientCountMax"), clients);
                metadata["gameViewportWidthMin"] = Math.Min(metadata.Value<int>("gameViewportWidthMin"), bounds.Width);
                metadata["gameViewportWidthMax"] = Math.Max(metadata.Value<int>("gameViewportWidthMax"), bounds.Width);
                metadata["gameViewportHeightMin"] = Math.Min(metadata.Value<int>("gameViewportHeightMin"), bounds.Height);
                metadata["gameViewportHeightMax"] = Math.Max(metadata.Value<int>("gameViewportHeightMax"), bounds.Height);
                if (!root.PerformanceGameVisible(session)) session.Performance.Record(PerformanceMetric.ForegroundNotVisibleSamples, 1);
            }
            if (session.BotEngine?.IsRunning == true) session.Performance.Record(PerformanceMetric.BotRunningSamples, 1);
            using (Process process = Process.GetCurrentProcess())
            {
                double cpu = process.TotalProcessorTime.TotalMilliseconds;
                session.Performance.Record(PerformanceMetric.HostCpuMs, Math.Max(0, cpu - hostCpu)); hostCpu = cpu;
                session.Performance.Record(PerformanceMetric.HostPrivateBytes, process.PrivateMemorySize64);
                session.Performance.Record(PerformanceMetric.HostWorkingSetBytes, process.WorkingSet64);
                session.Performance.Record(PerformanceMetric.HostManagedBytes, GC.GetTotalMemory(false));
            }
            RuffleFlashBridge bridge = session.FlashBridge as RuffleFlashBridge;
            if (bridge == null) return;
            bridge.SamplePerformanceQueue();
            long bytes = 0; double delta = 0;
            foreach (int id in bridge.DiagnosticBrowserProcessIds().Take(64))
            {
                try
                {
                    using (Process process = Process.GetProcessById(id))
                    {
                        bytes += process.PrivateMemorySize64;
                        double cpu = process.TotalProcessorTime.TotalMilliseconds, previous;
                        if (browserCpu.TryGetValue(id, out previous)) delta += Math.Max(0, cpu - previous);
                        if (browserCpu.Count < 64 || browserCpu.ContainsKey(id)) browserCpu[id] = cpu;
                    }
                }
                catch (Exception) { session.Performance.Record(PerformanceMetric.BrowserProcessSamplesUnavailable, 1); }
            }
            session.Performance.Record(PerformanceMetric.BrowserPrivateBytes, bytes);
            session.Performance.Record(PerformanceMetric.BrowserCpuMs, delta);
        }

        private void Stop(string reason)
        {
            if (stopped) return;
            stopped = true; timer.Stop(); timer.Dispose();
            try
            {
                if (collecting && !session.IsDisposed)
                {
                    string batch = session.FlashBridge.Call<string>("SetPerformanceCapture", false, session.Performance.Generation);
                    if (!string.IsNullOrEmpty(batch)) session.Performance.AcceptProbe(batch);
                    else session.Performance.Record(PerformanceMetric.ProbeFinalBatchUnavailable, 1);
                }
            }
            catch (Exception) { session.Performance.Record(PerformanceMetric.ProbeFinalBatchUnavailable, 1); }
            session.Performance.End();
            if (ReferenceEquals(PerformanceCapture.ActiveShellCapture, session.Performance)) PerformanceCapture.ActiveShellCapture = null;
            JObject report = session.Performance.Snapshot();
            report["metadata"] = metadata ?? new JObject { ["engine"] = session.FlashBridge.Engine.ToString(), ["scenario"] = settings.Scenario };
            report["completion"] = collecting ? reason : "cancelled-before-window";
            report["gcCollections"] = collecting ? new JArray(Enumerable.Range(0, 3).Select(i => GC.CollectionCount(i) - initialGc[i])) : (JToken)JValue.CreateNull();
            try { reportSink(report); }
            catch (Exception) { StartupDiagnostics.RecordException("Performance report export", new IOException("The aggregate performance report could not be saved."), false); }
        }

        internal static void SaveReport(JObject report, string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "benchmark-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
            AtomicFile.WriteAllLines(path, new[] { report.ToString(Newtonsoft.Json.Formatting.Indented) });
            foreach (FileInfo file in new DirectoryInfo(directory).GetFiles("benchmark-*.json")
                .Where(file => Regex.IsMatch(file.Name, "^benchmark-[0-9]{8}-[0-9]{6}-[a-f0-9]{32}\\.json$"))
                .OrderByDescending(file => file.LastWriteTimeUtc).Skip(20))
                try { file.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Dispose() { Stop("session-ended"); }
    }
}

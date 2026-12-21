using Grimoire.Clients;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Forms;

internal static class PerformanceCaptureSmoke
{
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static long Count(JObject report, PerformanceMetric metric) { return report["metrics"][metric.ToString()].Value<long>("count"); }
    [STAThread]
    private static int Main()
    {
        try
        {
            Assert(PerformanceCaptureOptions.Parse(new string[0]) == null, "Capture must default off.");
            PerformanceCaptureOptions options = PerformanceCaptureOptions.Parse(new[] { "--performance-capture", "--performance-duration-seconds=5", "--performance-warmup-seconds=0", "--performance-scenario=crowded" });
            Assert(options.DurationSeconds == 5 && options.WarmupSeconds == 0 && options.Scenario == "crowded", "Capture options were not parsed.");
            try { PerformanceCaptureOptions.Parse(new[] { "--performance-capture", "--performance-scenario=private-room-marker" }); throw new InvalidOperationException("Arbitrary scenario labels were accepted."); }
            catch (ArgumentException) { }
            PerformanceCapture capture = new PerformanceCapture(), other = new PerformanceCapture();
            capture.Record(PerformanceMetric.BridgeRoundTripMs, 12);
            Assert(!capture.Enabled && !capture.Snapshot()["metrics"].HasValues, "Disabled capture accumulated metrics.");
            capture.Begin();
            Parallel.For(0, 10000, index => capture.Record(PerformanceMetric.BridgeRoundTripMs, index % 2 == 0 ? 10 : 30));
            JObject snapshot = capture.Snapshot();
            Assert(Count(snapshot, PerformanceMetric.BridgeRoundTripMs) == 10000, "Concurrent increments were lost.");
            Assert(snapshot["metrics"]["BridgeRoundTripMs"].Value<double>("p95UpperBound") == 33.334, "Histogram quantile bounds changed.");
            Assert(!other.Snapshot()["metrics"].HasValues, "Counters leaked across sessions.");
            JObject batch = JObject.Parse("{ 'kind':'stage','generation':1,'counts':[0,0,0,1,0,0,0,0,0,0,0,0,0,0,0,0], 'sumMs':10, 'minMs':10, 'maxMs':10, 'cap':60, 'overBudget':0, 'stalls':0, 'known':true, 'animations':true, 'world':true, 'players':5, 'hidden':0, 'quality':'HIGH', 'gameVersion':'R0055', 'privatePayload':'private-room-marker' }");
            batch["generation"] = capture.Generation;
            Assert(capture.AcceptProbe(batch.ToString()), "A valid stage batch was rejected.");
            Assert(!capture.Snapshot().ToString().Contains("private-room-marker"), "Raw probe data leaked into the report.");
            JObject invalid = (JObject)batch.DeepClone(); invalid["counts"][0] = -1;
            Assert(!capture.AcceptProbe(invalid.ToString()), "Negative histogram counts were accepted.");
            Assert(Count(capture.Snapshot(), PerformanceMetric.StageUpdateIntervalMs) == 1, "A rejected batch partially mutated the histogram.");
            invalid = (JObject)batch.DeepClone(); invalid["quality"] = new JObject(new JProperty("secret", "private-room-marker"));
            Assert(!capture.AcceptProbe(invalid.ToString()) && Count(capture.Snapshot(), PerformanceMetric.StageUpdateIntervalMs) == 1, "Malformed optional metadata partially merged.");
            Assert(PerformanceCapture.CallCategory("private-function-marker") == PerformanceMetric.BridgeOtherCalls, "Arbitrary function keys were retained.");
            PerformanceStamp old = capture.Stamp(); capture.End(); snapshot = capture.Snapshot();
            capture.Record(PerformanceMetric.BridgeRoundTripMs, 99);
            Assert(Count(capture.Snapshot(), PerformanceMetric.BridgeRoundTripMs) == 10000, "Ended capture kept changing.");
            capture.Begin(); capture.Duration(PerformanceMetric.BridgeRoundTripMs, old);
            Assert(Count(capture.Snapshot(), PerformanceMetric.BridgeRoundTripMs) == 0, "An old timing crossed capture generations.");
            Assert(!capture.AcceptProbe(batch.ToString()), "A late batch crossed capture generations.");
            capture.End();

            CheckController(options);

            string output = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "performance-report-smoke-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "benchmark-user-notes.json"), "private-user-file-marker");
                Type controller = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.PerformanceCaptureController", true);
                MethodInfo save = controller.GetMethod("SaveReport", BindingFlags.Static | BindingFlags.NonPublic);
                for (int i = 0; i < 23; i++) save.Invoke(null, new object[] { snapshot, output });
                Assert(Directory.GetFiles(output, "benchmark-*.json").Length == 21, "Report retention was not bounded to owned files.");
                Assert(File.ReadAllText(Path.Combine(output, "benchmark-user-notes.json")) == "private-user-file-marker", "Retention changed a user-owned file.");
            }
            finally
            {
                // The unique child was created by this test beneath its executable output.
                string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (Path.GetFullPath(output).StartsWith(root, StringComparison.OrdinalIgnoreCase)) Directory.Delete(output, true);
            }
            Console.WriteLine("PASS: opt-in options, bounded concurrent histograms, generation isolation, malformed probes, privacy and owned-report retention.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }

    private static void CheckController(PerformanceCaptureOptions options)
    {
        FakeBridge bridge = new FakeBridge();
        using (ClientSession session = new ClientSession("private-client-marker", bridge))
        {
            session.MarkInitializing(); bridge.Progress(); session.GameState.IsLoggedIn = true;
            Type type = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.PerformanceCaptureController", true);
            JObject saved = null;
            Action<JObject> sink = report => saved = report;
            using (IDisposable controller = (IDisposable)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { session, options, sink }, null))
            {
                MethodInfo tick = type.GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic);
                tick.Invoke(controller, new object[] { null, EventArgs.Empty });
                Assert(session.Performance.Enabled && bridge.Enabled, "The controller did not start its explicitly enabled probe.");
                typeof(PerformanceCapture).GetField("started", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(session.Performance, Stopwatch.GetTimestamp() - Stopwatch.Frequency * 6);
                tick.Invoke(controller, new object[] { null, EventArgs.Empty });
                Assert(saved != null && saved.Value<string>("completion") == "completed" && !session.Performance.Enabled && !bridge.Enabled,
                    "Timed capture did not stop, freeze and export its report.");
                Assert(!saved.ToString().Contains("private-client-marker"), "The controller exported a session identity.");
            }
        }
    }

    private sealed class FakeBridge : IFlashBridge
    {
        public bool Enabled;
        public GameEngineKind Engine { get { return GameEngineKind.FlashActiveX; } }
        public AxShockwaveFlashObjects.AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public event Action<int> SwfLoadProgress;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public void Progress() { SwfLoadProgress(100); }
        public T Call<T>(string function, params object[] args)
        {
            if (function != "SetPerformanceCapture") return default(T);
            Enabled = (bool)args[0];
            return (T)(object)("{\"enabled\":" + (Enabled ? "true" : "false") + ",\"generation\":" + args[1] + "}");
        }
        public object Call(string function, Type type, params object[] args) { return null; }
        public T CallWithStringArguments<T>(string function, params string[] args) { return default(T); }
        public string CallString(string function, params object[] args) { return null; }
        public string CallGameFunction(string path, params object[] args) { return null; }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public T GetGameObject<T>(string path, T fallback = default(T)) { return fallback; }
        public void SetGameObject(string path, object value) { }
        public void LoadMovie(byte[] swf) { }
        public void Dispose() { }
    }
}

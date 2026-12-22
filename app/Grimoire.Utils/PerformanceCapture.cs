using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Grimoire.Utils
{
    // Fixed metric vocabulary: never use callback names, arguments, URLs or IDs as keys.
    public enum PerformanceMetric
    {
        BridgeAsyncCalls, BridgeCompatibilityWaitMs, BridgeInvocationQueueDepth,
        NotificationBatches, NotificationBatchEntries, NotificationDirectEntries, NotificationBatchWireUtf16Chars, NotificationBatchAdmissionMs,
        NotificationBatchOldestWaitMs, NotificationRejectedBatches, NotificationStaleBatches, NotificationSequenceErrors, NotificationDiscardedOnFault,
        HotStateFetches, HotStateServedReads, HotStateFallbackReads, OptionWriteRequests, OptionWritesApplied, OptionWritesAlreadyCurrent, OptionWritesCoalesced,
        BridgeRoundTripMs, BridgeUiWaitMs, BridgeExecuteMs, BridgeRequestUtf16Chars, BridgeResponseUtf16Chars,
        BridgeReadCalls, BridgeCommandCalls, BridgeOtherCalls, DiagnosticCalls, BridgeFailures,
        BridgeTimeouts, BridgeReentryRejections, HostDispatchMs, HostMessageUtf16Chars,
        CallbackWaitMs, CallbackHandlerMs, CallbackRejected,
        ShellWaitMs, ShellHandlerMs, ShellRequestUtf16Chars, ShellStateBuildMs, ShellStateUtf16Chars,
        AdapterAdmissionWaitMs, AssetRequestMs, AssetResponseBytes, AssetFailures, SocketInboundBytes, SocketOutboundBytes,
        StageUpdateIntervalMs, BrowserRafIntervalMs, StageFramesOverBudget, StageStallsOver100Ms,
        InvalidProbeBatches, ProbeFinalBatchUnavailable, SceneUnknownBatches, AnimationsOffBatches, HiddenWorldBatches, HiddenAvatarBatches, CallbackUntimedHeadSamples,
        UiHeartbeatDelayMs, HostPrivateBytes, HostWorkingSetBytes, HostManagedBytes, HostCpuMs, BrowserPrivateBytes, BrowserCpuMs,
        BrowserProcessSamplesUnavailable, ForegroundNotVisibleSamples, BotRunningSamples,
        ShellAdmissionRejected, ShellDuplicateRejected, ShellExpiredRequests, ShellAbandonedRequests,
        ShellOutstandingUtf16Chars, ShellSchedulingYields, ShellStateCoalesced,
        AssetStreamBufferBytes, AssetFirstByteMs, AssetPartialResponseBytes,
        AssetCacheHits, AssetCacheMisses, AssetCacheBypasses, AssetCacheSavedBytes, AssetCacheStores,
        AssetCacheExpired, AssetCacheEvictions, AssetCacheAdmissionRejected, AssetCacheRetainedBytes,
        ForegroundCallbackTurns, BackgroundCallbackTurns, CallbackSchedulingYields, Count
    }

    public struct PerformanceStamp
    {
        internal long Ticks;
        internal int Generation;
    }

    /// <summary>Opt-in, fixed-memory aggregate counters. Disabled paths allocate nothing.</summary>
    public sealed class PerformanceCapture
    {
        internal static readonly double[] Bounds = { 1, 4, 8, 12, 16.667, 20, 25, 33.334, 40, 50, 66.667, 100, 200, 500, 1000, double.PositiveInfinity };
        private sealed class Aggregate
        {
            internal long Count;
            internal double Sum, Min = double.PositiveInfinity, Max;
            internal readonly long[] Buckets = new long[Bounds.Length];
        }
        private readonly object sync = new object();
        private Aggregate[] values;
        private int generation, enabled;
        private long started, stopped;
        private int callbackDepth, callbackPeak, shellDepth, shellPeak, playerMin = int.MaxValue, playerMax;
        private long callbackCharacters, callbackPeakCharacters;
        private double oldestCallbackMs, stageCapMin = double.PositiveInfinity, stageCapMax;
        private string gameVersion;
        private readonly HashSet<string> qualities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private double browserCssWidth, browserCssHeight, browserScale;
        internal static PerformanceCapture ActiveShellCapture;

        public bool Enabled => Volatile.Read(ref enabled) != 0;
        public int Generation => Volatile.Read(ref generation);
        public double ElapsedMilliseconds => started == 0 ? 0 : ((stopped == 0 ? Stopwatch.GetTimestamp() : stopped) - started) * 1000.0 / Stopwatch.Frequency;

        public void Begin()
        {
            lock (sync)
            {
                if (Enabled) throw new InvalidOperationException("A capture is already running.");
                values = Enumerable.Range(0, (int)PerformanceMetric.Count).Select(_ => new Aggregate()).ToArray();
                generation++;
                callbackDepth = callbackPeak = shellDepth = shellPeak = playerMax = 0;
                callbackCharacters = callbackPeakCharacters = 0;
                oldestCallbackMs = stageCapMax = 0;
                playerMin = int.MaxValue;
                stageCapMin = double.PositiveInfinity;
                qualities.Clear(); gameVersion = null; browserCssWidth = browserCssHeight = browserScale = 0;
                stopped = 0;
                started = Stopwatch.GetTimestamp();
                Volatile.Write(ref enabled, 1);
            }
        }

        public void End()
        {
            lock (sync) { if (Enabled) stopped = Stopwatch.GetTimestamp(); Volatile.Write(ref enabled, 0); }
        }

        public PerformanceStamp Stamp() => Enabled
            ? new PerformanceStamp { Ticks = Stopwatch.GetTimestamp(), Generation = Generation } : default(PerformanceStamp);

        public PerformanceStamp CallStamp(string function)
        {
            if (!Enabled) return default(PerformanceStamp);
            Record(CallCategory(function), 1);
            return Stamp();
        }

        public double Age(PerformanceStamp stamp) => stamp.Ticks == 0 || stamp.Generation != Generation ? 0
            : (Stopwatch.GetTimestamp() - stamp.Ticks) * 1000.0 / Stopwatch.Frequency;

        public void Duration(PerformanceMetric metric, PerformanceStamp stamp)
        {
            if (stamp.Ticks == 0 || !Enabled) return;
            lock (sync) if (stamp.Generation == generation)
                Record(metric, (Stopwatch.GetTimestamp() - stamp.Ticks) * 1000.0 / Stopwatch.Frequency);
        }

        public void Record(PerformanceMetric metric, double value)
        {
            if (!Enabled || (int)metric < 0 || metric >= PerformanceMetric.Count || double.IsNaN(value) || double.IsInfinity(value) || value < 0) return;
            lock (sync)
            {
                if (!Enabled) return;
                Aggregate item = values[(int)metric];
                item.Count++; item.Sum += value; item.Min = Math.Min(item.Min, value); item.Max = Math.Max(item.Max, value);
                for (int i = 0; i < Bounds.Length; i++) if (value <= Bounds[i]) { item.Buckets[i]++; break; }
            }
        }

        public void CallbackQueue(int depth, long characters, double oldestMilliseconds)
        {
            if (!Enabled) return;
            lock (sync)
            {
                if (!Enabled) return;
                callbackDepth = depth; callbackPeak = Math.Max(callbackPeak, depth);
                callbackCharacters = Math.Max(0, characters); callbackPeakCharacters = Math.Max(callbackPeakCharacters, callbackCharacters);
                oldestCallbackMs = Math.Max(oldestCallbackMs, oldestMilliseconds);
            }
        }

        public void ShellQueue(int depth)
        {
            if (!Enabled) return;
            lock (sync) { if (Enabled) { shellDepth = depth; shellPeak = Math.Max(shellPeak, depth); } }
        }

        public static PerformanceMetric CallCategory(string function)
        {
            switch (function)
            {
                case "GetBridgeStatus": case "SetPerformanceCapture": return PerformanceMetric.DiagnosticCalls;
                case "getGameObject": case "getGameObjectS": case "Health": case "Mana": case "IsLoggedIn":
                case "GetHotState":
                case "HasTarget": case "Players": case "MapLoadComplete": return PerformanceMetric.BridgeReadCalls;
                case "SetFPS": case "SetFrameRate": case "UseSkill": case "AttackMonster": case "Join":
                case "ApplyHotOption":
                case "setGameObject": case "sendClientPacket": return PerformanceMetric.BridgeCommandCalls;
                default: return PerformanceMetric.BridgeOtherCalls;
            }
        }

        // Probe payloads have a closed schema. Only numeric aggregates/booleans are retained.
        public bool AcceptProbe(string json)
        {
            if (!Enabled) return false;
            try
            {
                if (string.IsNullOrEmpty(json) || json.Length > 4096) throw new FormatException();
                JObject data = JObject.Parse(json);
                string kind = data.Value<string>("kind");
                if ((kind != "stage" && kind != "browser") || data["generation"]?.Type != JTokenType.Integer) throw new FormatException();
                if (data.Value<int>("generation") != Generation) return false;
                JArray counts = data["counts"] as JArray;
                if (counts == null || counts.Count != Bounds.Length) throw new FormatException();
                long[] batch = counts.Select(item => item.Type == JTokenType.Integer ? item.Value<long>() : -1).ToArray();
                if (batch.Any(item => item < 0 || item > 10000) || batch.Sum() > 10000) throw new FormatException();
                if (data["sumMs"]?.Type != JTokenType.Integer && data["sumMs"]?.Type != JTokenType.Float) throw new FormatException();
                double sum = data.Value<double>("sumMs");
                if (double.IsNaN(sum) || double.IsInfinity(sum) || sum < 0 || sum > 600000) throw new FormatException();
                if (batch.Sum() == 0 && sum != 0) throw new FormatException();
                if (new[] { "minMs", "maxMs" }.Any(key => data[key]?.Type != JTokenType.Integer && data[key]?.Type != JTokenType.Float)) throw new FormatException();
                double minimum = data.Value<double>("minMs"), maximum = data.Value<double>("maxMs");
                if (double.IsNaN(minimum) || double.IsInfinity(minimum) || double.IsNaN(maximum) || double.IsInfinity(maximum)
                    || minimum < 0 || maximum < minimum || maximum > 600000
                    || sum < minimum * batch.Sum() - .01 || sum > maximum * batch.Sum() + .01) throw new FormatException();
                double cap = 0; int players = 0, hidden = 0;
                bool known = false, animations = false, world = false;
                long over = 0, stalls = 0;
                string quality = null, version = null;
                double width = 0, height = 0, scale = 0;
                if (kind == "stage")
                {
                    if ((data["cap"]?.Type != JTokenType.Integer && data["cap"]?.Type != JTokenType.Float)
                        || new[] { "players", "hidden", "overBudget", "stalls" }.Any(key => data[key]?.Type != JTokenType.Integer)
                        || new[] { "known", "animations", "world" }.Any(key => data[key]?.Type != JTokenType.Boolean)) throw new FormatException();
                    cap = data.Value<double>("cap"); players = data.Value<int>("players"); hidden = data.Value<int>("hidden");
                    if (double.IsNaN(cap) || double.IsInfinity(cap) || cap < 1 || cap > 1000 || players < 0 || players > 10000 || hidden < 0 || hidden > players) throw new FormatException();
                    known = data["known"]?.Type == JTokenType.Boolean && data.Value<bool>("known");
                    animations = data["animations"]?.Type == JTokenType.Boolean && data.Value<bool>("animations");
                    world = data["world"]?.Type == JTokenType.Boolean && data.Value<bool>("world");
                    over = data.Value<long>("overBudget"); stalls = data.Value<long>("stalls");
                    if (over < 0 || over > batch.Sum() || stalls < 0 || stalls > batch.Sum()) throw new FormatException();
                    quality = data.Value<string>("quality"); version = data.Value<string>("gameVersion");
                }
                else
                {
                    width = data.Value<double>("cssWidth"); height = data.Value<double>("cssHeight"); scale = data.Value<double>("deviceScale");
                }
                lock (sync)
                {
                    if (!Enabled || data.Value<int>("generation") != generation) return false;
                    Aggregate target = values[(int)(kind == "stage" ? PerformanceMetric.StageUpdateIntervalMs : PerformanceMetric.BrowserRafIntervalMs)];
                    target.Count += batch.Sum(); target.Sum += sum;
                    for (int i = 0; i < batch.Length; i++)
                    {
                        target.Buckets[i] += batch[i];
                    }
                    if (batch.Sum() != 0) { target.Min = Math.Min(target.Min, minimum); target.Max = Math.Max(target.Max, maximum); }
                    if (kind == "stage")
                    {
                        if (new[] { "low", "medium", "high", "best", "8x8", "16x16", "8x8linear", "16x16linear" }.Contains(quality?.ToLowerInvariant())) qualities.Add(quality.ToLowerInvariant());
                        if (version != null && version.Length <= 48 && Regex.IsMatch(version, "^[Rr]?[0-9]+([._-][0-9]+)*$")) gameVersion = version;
                        stageCapMin = Math.Min(stageCapMin, cap); stageCapMax = Math.Max(stageCapMax, cap);
                        playerMin = Math.Min(playerMin, players); playerMax = Math.Max(playerMax, players);
                        Record(PerformanceMetric.StageFramesOverBudget, over); Record(PerformanceMetric.StageStallsOver100Ms, stalls);
                        if (!known) Record(PerformanceMetric.SceneUnknownBatches, 1);
                        if (known && !animations) Record(PerformanceMetric.AnimationsOffBatches, 1);
                        if (known && !world) Record(PerformanceMetric.HiddenWorldBatches, 1);
                        if (hidden > 0) Record(PerformanceMetric.HiddenAvatarBatches, 1);
                    }
                    else
                    {
                        if (width >= 0 && width <= 32768 && height >= 0 && height <= 32768 && scale >= .25 && scale <= 8)
                        { browserCssWidth = width; browserCssHeight = height; browserScale = scale; }
                    }
                }
                return true;
            }
            catch (Exception exception) when (exception is Newtonsoft.Json.JsonException || exception is FormatException
                || exception is OverflowException || exception is InvalidCastException || exception is ArgumentException)
            { Record(PerformanceMetric.InvalidProbeBatches, 1); return false; }
        }

        public JObject Snapshot()
        {
            lock (sync)
            {
                JObject metrics = new JObject();
                if (values != null) for (int i = 0; i < values.Length; i++)
                {
                    Aggregate item = values[i];
                    string name = ((PerformanceMetric)i).ToString();
                    metrics[name] = new JObject
                    {
                        ["unit"] = name.EndsWith("Ms", StringComparison.Ordinal) ? "milliseconds" : name.EndsWith("Bytes", StringComparison.Ordinal) ? "bytes" : name.EndsWith("Chars", StringComparison.Ordinal) ? "utf16-code-units" : "events",
                        ["count"] = item.Count, ["sum"] = item.Sum,
                        ["min"] = item.Count == 0 ? JValue.CreateNull() : new JValue(item.Min),
                        ["max"] = item.Count == 0 ? JValue.CreateNull() : new JValue(item.Max),
                        ["p50UpperBound"] = Quantile(item, .50), ["p95UpperBound"] = Quantile(item, .95), ["p99UpperBound"] = Quantile(item, .99),
                        ["buckets"] = new JArray(item.Buckets)
                    };
                }
                return new JObject
                {
                    ["schemaVersion"] = 1, ["elapsedMs"] = started == 0 ? 0 : ((stopped == 0 ? Stopwatch.GetTimestamp() : stopped) - started) * 1000.0 / Stopwatch.Frequency,
                    ["bucketUpperBounds"] = new JArray(Bounds.Select(value => double.IsInfinity(value) ? JValue.CreateNull() : new JValue(value))),
                    ["stageSamplesPresent"] = values != null && values[(int)PerformanceMetric.StageUpdateIntervalMs].Count > 0,
                    ["gameVersion"] = gameVersion, ["observedStageQualities"] = new JArray(qualities.OrderBy(value => value)),
                    ["browserSurface"] = new JObject { ["cssWidthLast"] = browserCssWidth, ["cssHeightLast"] = browserCssHeight, ["deviceScaleLast"] = browserScale },
                    ["metrics"] = metrics,
                    ["callbackQueue"] = new JObject { ["current"] = callbackDepth, ["peak"] = callbackPeak, ["retainedUtf16Chars"] = callbackCharacters, ["peakUtf16Chars"] = callbackPeakCharacters, ["maxObservedOldestAgeMs"] = oldestCallbackMs },
                    ["shellQueue"] = new JObject { ["current"] = shellDepth, ["peak"] = shellPeak },
                    ["scene"] = new JObject { ["minObservedAvatars"] = playerMin == int.MaxValue ? JValue.CreateNull() : new JValue(playerMin), ["maxObservedAvatars"] = playerMin == int.MaxValue ? JValue.CreateNull() : new JValue(playerMax),
                        ["minStageCap"] = double.IsPositiveInfinity(stageCapMin) ? JValue.CreateNull() : new JValue(stageCapMin), ["maxStageCap"] = stageCapMax == 0 ? JValue.CreateNull() : new JValue(stageCapMax) }
                };
            }
        }

        private static JToken Quantile(Aggregate item, double fraction)
        {
            long total = 0, target = (long)Math.Ceiling(item.Count * fraction);
            if (target == 0) return JValue.CreateNull();
            for (int i = 0; i < Bounds.Length; i++) { total += item.Buckets[i]; if (total >= target) return double.IsInfinity(Bounds[i]) ? JValue.CreateNull() : new JValue(Bounds[i]); }
            return JValue.CreateNull();
        }
    }
}

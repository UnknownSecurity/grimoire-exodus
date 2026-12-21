using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Threading;

namespace Grimoire.Clients
{
    /// <summary>Ruffle-only, explicitly scoped scalar reads. Never retains a snapshot between evaluations.</summary>
    internal sealed class HotStateCoordinator
    {
        private static readonly AsyncLocal<ReadScope> ambient = new AsyncLocal<ReadScope>();
        private readonly ClientSession session;
        private readonly object optionSync = new object();
        private readonly OptionAck[] acknowledgements = new OptionAck[3];
        private int epoch;
        internal HotStateCoordinator(ClientSession session) { this.session = session; }
        internal bool Available => !session.IsDisposed && session.IsReady && session.GameState.IsLoggedIn
            && session.FlashBridge.Engine == GameEngineKind.Ruffle && session.BootstrapStatus?.HotStateProtocol == 1;
        internal void Invalidate() { Interlocked.Increment(ref epoch); }

        internal static IDisposable Begin()
        {
            HotStateCoordinator owner = ClientSessionContext.Resolve()?.HotState;
            if (owner?.Available != true) return EmptyScope.Instance;
            try { return new ReadScope(owner); }
            catch (ObjectDisposedException) { return EmptyScope.Instance; }
        }

        internal static bool TryRead<T>(string field, out T result)
        {
            result = default(T);
            Type expected;
            switch (field)
            {
                case "health": case "healthMax": case "mana": case "manaMax": case "state":
                case "walkSpeed": case "cutscenes": expected = typeof(int); break;
                case "hasTarget": case "targetSelf": case "mapLoaded": expected = typeof(bool); break;
                default: return false;
            }
            ReadScope scope = ambient.Value;
            if (typeof(T) != expected || scope == null || scope.Disposed || scope.Thread != Thread.CurrentThread.ManagedThreadId
                || !ReferenceEquals(scope.Owner.session, ClientSessionContext.Resolve()) || !scope.Owner.Available) return false;
            return scope.Read(field, out result);
        }

        internal static string FunctionField(string function)
        {
            switch (function)
            {
                case "Health": return "health"; case "HealthMax": return "healthMax";
                case "Mana": return "mana"; case "ManaMax": return "manaMax";
                case "State": return "state"; case "HasTarget": return "hasTarget";
                case "MapLoadComplete": return "mapLoaded"; default: return null;
            }
        }
        internal static string PathField(string path)
        {
            switch (path)
            {
                case "world.WALKSPEED": return "walkSpeed";
                case "world.myAvatar.target.isMyAvatar": return "targetSelf";
                case "mcExtSWF.numChildren": return "cutscenes"; default: return null;
            }
        }

        // Pure scalar reads do not invalidate their own evaluation. Every other game call does.
        internal static bool IsScalarRead(string function, object[] arguments)
        {
            return function == "GetHotState" || FunctionField(function) != null
                || (function == "getGameObject" && arguments?.Length == 1 && PathField(arguments[0] as string) != null);
        }

        internal bool TryWrite(string option, object value)
        {
            int index = option == "animations" ? 0 : option == "worldVisible" ? 1 : option == "walkSpeed" ? 2 : -1;
            if (index < 0 || !Available || (index == 2 ? !(value is int) : !(value is bool))) return false;
            int before = Volatile.Read(ref epoch);
            lock (optionSync)
            {
                OptionAck previous = acknowledgements[index];
                // Coalesce duplicate UI bindings only within a short confirmed context.
                if (index != 2 && previous != null && previous.Epoch == before && Equals(previous.Value, value)
                    && Age(previous.At) <= 100)
                { session.Performance.Record(PerformanceMetric.OptionWritesCoalesced, 1); return true; }
            }
            session.Performance.Record(PerformanceMetric.OptionWriteRequests, 1);
            string response = session.FlashBridge.Call<string>("ApplyHotOption", option, value);
            try
            {
                if (string.IsNullOrEmpty(response) || response.Length > 512) return false;
                JObject data = JObject.Parse(response);
                if (data["protocol"]?.Type != JTokenType.Integer || data.Value<int>("protocol") != 1
                    || data["applied"]?.Type != JTokenType.Boolean || !data.Value<bool>("applied")
                    || data.Value<string>("option") != option || data["changed"]?.Type != JTokenType.Boolean
                    || data["value"]?.Type != (index == 2 ? JTokenType.Integer : JTokenType.Boolean)
                    || !Equals(index == 2 ? (object)data.Value<int>("value") : data.Value<bool>("value"), value)) return false;
                // Invoke invalidates once before this write; pumped callbacks/newer calls add epochs.
                if (index != 2 && Volatile.Read(ref epoch) == unchecked(before + 1) && Available)
                    lock (optionSync) acknowledgements[index] = new OptionAck { Epoch = unchecked(before + 1), Value = value, At = Stopwatch.GetTimestamp() };
                session.Performance.Record(data.Value<bool>("changed") ? PerformanceMetric.OptionWritesApplied : PerformanceMetric.OptionWritesAlreadyCurrent, 1);
                return true;
            }
            catch (Exception exception) when (exception is Newtonsoft.Json.JsonException || exception is ArgumentException
                || exception is FormatException || exception is InvalidCastException || exception is OverflowException) { return false; }
        }

        private static double Age(long stamp) => (Stopwatch.GetTimestamp() - stamp) * 1000.0 / Stopwatch.Frequency;
        private sealed class OptionAck { internal int Epoch; internal object Value; internal long At; }
        private sealed class EmptyScope : IDisposable { internal static readonly EmptyScope Instance = new EmptyScope(); public void Dispose() { } }
        private sealed class ReadScope : IDisposable
        {
            internal readonly HotStateCoordinator Owner;
            internal readonly int Thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            internal bool Disposed;
            private readonly ReadScope previous;
            private readonly IDisposable sessionContext;
            private JObject data;
            private int sampledEpoch;
            private long at;
            private bool attempted, fetching;
            internal ReadScope(HotStateCoordinator owner)
            {
                Owner = owner;
                sessionContext = ClientSessionContext.Push(owner.session);
                previous = ambient.Value; ambient.Value = this;
            }
            internal bool Read<T>(string field, out T result)
            {
                result = default(T);
                int current = Volatile.Read(ref Owner.epoch);
                if (data != null && (sampledEpoch != current || Age(at) > 100)) { data = null; attempted = false; }
                if (data == null && !attempted && !fetching)
                {
                    attempted = true; fetching = true; at = Stopwatch.GetTimestamp(); sampledEpoch = current;
                    Owner.session.Performance.Record(PerformanceMetric.HotStateFetches, 1);
                    try
                    {
                        string json = Owner.session.FlashBridge.Call<string>("GetHotState");
                        JObject candidate = Parse(json);
                        if (candidate != null && current == Volatile.Read(ref Owner.epoch) && Owner.Available && Age(at) <= 100) data = candidate;
                    }
                    finally { fetching = false; }
                }
                if (data == null || sampledEpoch != Volatile.Read(ref Owner.epoch))
                { Owner.session.Performance.Record(PerformanceMetric.HotStateFallbackReads, 1); return false; }
                result = data.Value<T>(field);
                Owner.session.Performance.Record(PerformanceMetric.HotStateServedReads, 1);
                return true;
            }
            public void Dispose()
            {
                if (Disposed) return;
                Disposed = true; data = null;
                if (ReferenceEquals(ambient.Value, this)) ambient.Value = previous;
                sessionContext.Dispose();
            }
        }

        private static JObject Parse(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 2048) return null;
            try
            {
                JObject data = JObject.Parse(json);
                if (data["protocol"]?.Type != JTokenType.Integer || data.Value<int>("protocol") != 1
                    || data["ready"]?.Type != JTokenType.Boolean || !data.Value<bool>("ready")) return null;
                foreach (string key in new[] { "health", "healthMax", "mana", "manaMax", "state", "walkSpeed", "cutscenes" })
                    if (data[key]?.Type != JTokenType.Integer || data[key].Value<long>() < int.MinValue || data[key].Value<long>() > int.MaxValue) return null;
                foreach (string key in new[] { "hasTarget", "targetSelf", "mapLoaded" }) if (data[key]?.Type != JTokenType.Boolean) return null;
                // Copy only the closed scalar vocabulary, never unknown game data.
                JObject result = new JObject();
                foreach (string key in new[] { "health", "healthMax", "mana", "manaMax", "state", "walkSpeed", "cutscenes", "hasTarget", "targetSelf", "mapLoaded" }) result[key] = data[key].DeepClone();
                return result;
            }
            catch (Exception exception) when (exception is Newtonsoft.Json.JsonException || exception is ArgumentException
                || exception is FormatException || exception is InvalidCastException || exception is OverflowException) { return null; }
        }
    }
}

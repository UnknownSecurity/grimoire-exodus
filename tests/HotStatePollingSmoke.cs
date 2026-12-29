using Grimoire.Clients;
using Grimoire.Botting;
using Grimoire.Game;
using Grimoire.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class HotStatePollingSmoke
{
    private static readonly Type Coordinator = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.HotStateCoordinator");
    private static IDisposable Begin() { return (IDisposable)Coordinator.GetMethod("Begin", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null); }
    private static void Invalidate(ClientSession session)
    {
        object value = typeof(ClientSession).GetProperty("HotState", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session, null);
        Coordinator.GetMethod("Invalidate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(value, null);
    }
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    [STAThread]
    private static int Main()
    {
        try
        {
            using (ClientSession first = Create(GameEngineKind.Ruffle, true))
            using (ClientSession second = Create(GameEngineKind.Ruffle, true))
            using (ClientSession flash = Create(GameEngineKind.FlashActiveX, true))
            using (ClientSession old = Create(GameEngineKind.Ruffle, false))
            using (ClientSessionContext.Push(first))
            {
                FakeBridge bridge = (FakeBridge)first.FlashBridge;
                first.Performance.Begin();
                Assert(Player.Health == 42, "Unscoped reads must remain direct.");
                using (IDisposable readScope = Begin())
                {
                    Assert(Player.Health == 70 && Player.HealthMax == 100 && Player.Mana == 50, "The compound read did not use a coherent snapshot.");
                    Assert(Player.walkSpeed == 8 && !Player.targetOnSelf && Player.HasTarget, "Hot path fields were not mapped.");
                    Assert(bridge.Count("GetHotState") == 1, "A compound read made repeated snapshot calls.");
                    using (ClientSessionContext.Push(second)) using (Begin()) Assert(Player.Health == 70, "Another session lost its own snapshot.");
                    bridge.Health = 3;
                    Flash.Call("UseSkill", "1");
                    Assert(Player.Health == 3 && bridge.Count("GetHotState") == 2, "A mutation did not invalidate the snapshot.");
                    readScope.GetType().GetField("at",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(readScope,
                        System.Diagnostics.Stopwatch.GetTimestamp()-System.Diagnostics.Stopwatch.Frequency);
                    bridge.Health = 7;
                    Assert(Player.Health == 7 && bridge.Count("GetHotState") == 3, "An expired read scope reused an old sample.");
                }
                Assert(Player.Health == 42, "A snapshot escaped its evaluation scope.");
                bridge.Json = "{\"protocol\":1,\"ready\":true,\"health\":\"private-marker\"}";
                int before = bridge.Count("GetHotState");
                using (Begin()) Assert(Player.Health == 42 && Player.Mana == 21, "Malformed snapshots must fall back to legacy reads.");
                Assert(bridge.Count("GetHotState") == before + 1, "A malformed callback was retried for every field.");
                bridge.Json = null;
                bridge.During = function => { if (function == "GetHotState") { bridge.During = null; first.GameState.IsLoggedIn = false; first.GameState.IsLoggedIn = true; } };
                using (Begin()) Assert(Player.Health == 42, "A login change admitted a stale response.");
                foreach (ClientSession session in new[] { flash, old })
                    using (ClientSessionContext.Push(session)) using (Begin())
                    {
                        Assert(Player.Health == 42, "A compatibility bridge was changed by snapshot reads.");
                        Assert(((FakeBridge)session.FlashBridge).Count("GetHotState") == 0, "Unsupported bridges must never receive snapshot requests.");
                    }

                bridge.During = null;
                OptionsManager.DisableAnimations = true;
                OptionsManager.DisableAnimations = true;
                Assert(bridge.Count("ApplyHotOption") == 1, "Duplicate acknowledged scalar options were not coalesced.");
                Invalidate(first);
                OptionsManager.DisableAnimations = true;
                Assert(bridge.Count("ApplyHotOption") == 2, "Invalidation did not permit reconciliation.");
                bridge.FailOption = true;
                OptionsManager.DisableAnimations = false;
                Assert(bridge.Count("DisableAnimations") == 1, "A failed acknowledgement did not fall back to the legacy setter.");
                bridge.FailOption = false;
                OptionsManager.DisableAnimations = false;
                Assert(bridge.Count("ApplyHotOption") == 4, "A failed write was incorrectly cached.");
                int speedRequests = bridge.Count("ApplyHotOption");
                OptionsManager.SetWalkSpeed(); OptionsManager.SetWalkSpeed();
                Assert(bridge.Count("ApplyHotOption") == speedRequests+2, "A walk-speed reconciliation was suppressed by a recent acknowledgement.");
                OptionsManager.HidePlayers = true; OptionsManager.HidePlayers = true;
                OptionsManager.InfiniteRange = true; OptionsManager.InfiniteRange = true;
                Assert(bridge.Count("DestroyPlayers") == 2 && bridge.Count("SetInfiniteRange") == 2, "Avatar or skill-range operations were suppressed.");
                using (ClientSessionContext.Push(flash)) { OptionsManager.DisableAnimations = true; OptionsManager.DisableAnimations = true; }
                Assert(((FakeBridge)flash.FlashBridge).Count("ApplyHotOption") == 0 && ((FakeBridge)flash.FlashBridge).Count("DisableAnimations") == 2,
                    "Flash option writes must keep their legacy behavior.");

                // Cancel from inside a read (as a pumped UI callback can do). No subsequent write may run.
                first.OptionState.WalkSpeed = 99;
                first.OptionState.Timer = 1;
                first.OptionState.EnemyMagnet = false;
                bridge.During = function => { if (function == "getGameObject") { bridge.During = null; typeof(OptionsManager).GetMethod("Stop", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { null }); } };
                before = bridge.Count("ApplyHotOption");
                bool lostContext = false;
                Action<bool> observer = running => { if (!running && !ReferenceEquals(ClientSessionContext.Current, first)) lostContext = true; };
                OptionsManager.StateChanged += observer;
                Task settings;
                using (System.Threading.ExecutionContext.SuppressFlow()) settings = OptionsManager.ApplySettings();
                Assert(settings.Wait(5000), "A cancelled settings worker did not finish.");
                OptionsManager.StateChanged -= observer;
                Assert(!lostContext, "Settings completion observers lost the captured session context.");
                Assert(bridge.Count("ApplyHotOption") == before, "A cancelled worker wrote options after a pumped read.");
                first.Performance.End();
                string report = first.Performance.Snapshot().ToString();
                Assert(!report.Contains("private-marker"), "Raw hot-state payloads entered performance reports.");
            }
            Console.WriteLine("PASS: coherent scoped reads, mutation/login invalidation, malformed/unsupported fallback, session isolation, option acknowledgements, forced operations and cancelled-worker safety.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }
    private static ClientSession Create(GameEngineKind engine, bool supported)
    {
        FakeBridge bridge = new FakeBridge { EngineValue = engine, Supported = supported };
        ClientSession session = new ClientSession("Synthetic polling client", bridge);
        bridge.Session = session; session.MarkInitializing(); bridge.Ready(); session.GameState.IsLoggedIn = true;
        return session;
    }
    private sealed class FakeBridge : IFlashBridge, IGameReadyBridge
    {
        internal ClientSession Session; internal GameEngineKind EngineValue; internal bool Supported, FailOption;
        internal string Json; internal int Health = 70; internal Action<string> During;
        private readonly Dictionary<string,int> counts = new Dictionary<string,int>();
        public int Count(string name) { int count; return counts.TryGetValue(name, out count) ? count : 0; }
        public void Ready()
        {
            object[] args = { "{\"protocol\":1,\"ready\":true,\"ruffle\":"+(EngineValue == GameEngineKind.Ruffle ? "true" : "false")+",\"byteLoaded\":true,\"frameRate\":30,\"assetBase\":\"https://game.aq.com/game/gamefiles/\",\"hotStateProtocol\":"+(Supported ? "1" : "0")+"}", null };
            typeof(GameBridgeStatus).GetMethod("TryParse", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,args);
            IsGameReady = true; GameReady((GameBridgeStatus)args[1]);
        }
        public T Call<T>(string function, params object[] args)
        {
            counts[function] = Count(function)+1;
            if (!(bool)Coordinator.GetMethod("IsScalarRead", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] {function,args})) Invalidate(Session);
            if (During != null) During(function);
            object value = null;
            switch(function)
            {
                case "MapLoadComplete": value = true; break;
                case "GetHotState": value = Json ?? ("{\"protocol\":1,\"ready\":true,\"health\":"+Health+",\"healthMax\":100,\"mana\":50,\"manaMax\":60,\"state\":1,\"hasTarget\":true,\"targetSelf\":false,\"walkSpeed\":8,\"cutscenes\":0,\"mapLoaded\":true}"); break;
                case "ApplyHotOption": value = FailOption ? null : new JObject(new JProperty("protocol",1), new JProperty("applied",true), new JProperty("option",args[0]),new JProperty("value",args[1]),new JProperty("changed",true)).ToString(); break;
                case "Health": value = 42; break; case "Mana": value = 21; break;
                case "getGameObject": value = 8; break;
            }
            return value == null ? default(T) : (T)value;
        }
        public T CallWithStringArguments<T>(string function, params string[] args) { return Call<T>(function, (object[])(args ?? new string[0])); }
        public GameEngineKind Engine { get { return EngineValue; } }
        public bool IsGameReady { get; private set; }
        public AxShockwaveFlashObjects.AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public event Action<GameBridgeStatus> GameReady;
        public event Action<int> SwfLoadProgress;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public object Call(string function, Type resultType, params object[] args) { return null; }
        public string CallString(string function, params object[] args) { return Call<string>(function,args); }
        public string CallGameFunction(string path, params object[] args) { return Call<string>("callGameFunction",args); }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public T GetGameObject<T>(string path, T fallback = default(T)) { return Call<T>("getGameObject",path); }
        public void SetGameObject(string path, object value) { Call<object>("setGameObject",path,value); }
        public void LoadMovie(byte[] swf) { }
        public void Dispose() { }
    }
}

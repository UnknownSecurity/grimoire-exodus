using Grimoire.Botting.Commands.Misc;
using Grimoire.Clients;
using System;
using System.Reflection;
using System.Windows.Forms;

internal static class BootstrapReadinessSmoke
{
    [STAThread]
    private static int Main()
    {
        try
        {
            foreach (GameEngineKind engine in new[] { GameEngineKind.FlashActiveX, GameEngineKind.Ruffle })
                CheckEngine(engine);
            CheckBackgroundPolicy();
            Assert(Parse("{}") == null, "An unversioned readiness result was accepted.");
            Assert(Parse(Status(true, 30).Replace("\"ready\":true", "\"ready\":false")) == null,
                "A not-ready acknowledgement was accepted.");
            Assert(Parse(Status(true, 30).Replace("https://game.aq.com/game/gamefiles/", "https://invalid.example/")) == null,
                "An unexpected asset base was accepted.");
            Assert(Parse(Status(true, 30).Replace("\"protocol\":1", "\"protocol\":2")) == null,
                "An unsupported readiness protocol was accepted.");
            Console.WriteLine("PASS: download/readiness separation, frame-cap failure/retry/readback, legacy FPS ownership, late faults and disposal are isolated on both engines.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.GetBaseException().Message);
            return 1;
        }
    }

    private static void CheckEngine(GameEngineKind engine)
    {
        FakeBridge firstBridge = new FakeBridge(engine);
        FakeBridge secondBridge = new FakeBridge(engine);
        using (ClientSession first = new ClientSession("Bootstrap test A", firstBridge))
        using (ClientSession second = new ClientSession("Bootstrap test B", secondBridge))
        {
            first.MarkInitializing();
            second.MarkInitializing();
            ClientSession readyContext = null;
            first.StateChanged += delegate { if (first.IsReady) readyContext = ClientSessionContext.Current; };
            firstBridge.Progress(100);
            Assert(first.LoadProgress == 100 && !first.IsReady, "Download completion incorrectly readied the game.");
            firstBridge.Ready();
            Assert(first.IsReady && !second.IsReady, "Readiness crossed session boundaries.");
            Assert(ReferenceEquals(readyContext, first), "Deferred readiness observers lost their owning session context.");
            Assert(first.BootstrapStatus.IsRuffle == (engine == GameEngineKind.Ruffle), "Wrong bootstrap mode.");

            firstBridge.Response = null;
            Assert(!SetRate(first, 60, true), "A failed frame-cap request was marked as applied.");
            Assert(LastApplied(first) == -1 && first.OptionState.EffectiveFramesPerSecond == null,
                "A missing acknowledgement left a false effective rate.");
            firstBridge.Response = Status(engine == GameEngineKind.Ruffle, 24);
            Assert(!SetRate(first, 60, true) && LastApplied(first) == -1,
                "A mismatching readback was marked as applied.");
            Assert(first.OptionState.EffectiveFramesPerSecond == 24, "The actual stage cap was not recorded.");
            firstBridge.EchoRate = true;
            Assert(SetRate(first, 60, true) && LastApplied(first) == 60,
                "A successful retry did not acknowledge the cap.");
            Assert(second.OptionState.EffectiveFramesPerSecond == null, "Frame caps leaked into another session.");

            firstBridge.DuringCall = delegate
            {
                firstBridge.DuringCall = null;
                Assert(SetRate(first, 45, true), "A newer frame-cap request failed.");
            };
            Assert(!SetRate(first, 60, true) && first.OptionState.EffectiveFramesPerSecond == 45,
                "An older frame-cap result overwrote a newer request.");

            using (ClientSessionContext.Push(first))
                new CmdSetFPS { FPS = 73 }.Execute(null).GetAwaiter().GetResult();
            Assert(first.OptionState.UseCustomFrameRate && first.OptionState.DesiredFramesPerSecond == 73
                && first.OptionState.EffectiveFramesPerSecond == 73, "The legacy FPS command lost its requested or effective rate.");
            Assert(!(bool)typeof(Grimoire.Botting.ClientOptionState).GetProperty(
                "FrameRateManagedByPerformancePolicy", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(first.OptionState, null),
                "The legacy FPS command did not retain bot ownership.");

            first.MarkFaulted();
            firstBridge.Progress(100);
            firstBridge.Ready();
            Assert(!first.IsReady, "A late progress/readiness event resurrected a faulted session.");
            Assert(!SetRate(first, 60, true), "A faulted session accepted a frame-cap update.");

            secondBridge.Ready();
            secondBridge.EchoRate = true;
            secondBridge.DuringCall = second.Dispose;
            Assert(!SetRate(second, 60, true), "A disposed session accepted a late frame-cap result.");
        }
    }

    private static int LastApplied(ClientSession session)
    {
        return (int)typeof(Grimoire.Botting.ClientOptionState).GetProperty(
            "LastAppliedFramesPerSecond", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session.OptionState, null);
    }

    private static void CheckBackgroundPolicy()
    {
        Type type = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.RuffleBackgroundPolicy", true);
        object policy = Activator.CreateInstance(type, true);
        MethodInfo apply = type.GetMethod("ApplyFrameRate", BindingFlags.Instance | BindingFlags.NonPublic);
        var preferences = new Grimoire.Utils.AppPreferenceSnapshot();
        var bridge = new FakeBridge(GameEngineKind.Ruffle) { EchoRate = true };
        using (var session = new ClientSession("Background policy fixture", bridge))
        {
            session.MarkInitializing(); bridge.Ready();
            Func<bool, bool, bool> update = (active, realtime) => (bool)apply.Invoke(policy, new object[] { session, preferences, active, realtime });
            Assert(update(false, false) && bridge.RateCalls == 0, "Default background policy changed the stage cap.");
            preferences.ThrottleInactiveClients = true; preferences.InactiveClientFramesPerSecond = 15;
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 15, "Idle throttling failed.");
            int calls = bridge.RateCalls;
            Assert(update(false, false) && bridge.RateCalls == calls, "An unchanged cap crossed the bridge again.");
            Assert(update(false, true) && session.OptionState.EffectiveFramesPerSecond == 30, "Starting background work did not restore the acknowledged cap.");
            Assert(update(false, true) && bridge.RateCalls == calls + 1, "Realtime work lost frame-rate ownership.");
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 15, "Stopping work did not restore idle policy.");
            preferences.ThrottleInactiveClients = false;
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 30, "Disabling throttling restored a hard-coded cap.");
            preferences.UseActiveClientFrameRate = true; preferences.ActiveClientFramesPerSecond = 60;
            Assert(update(true, false) && session.OptionState.EffectiveFramesPerSecond == 60, "Active preset failed.");
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 30, "Leaving the active preset did not restore the prior cap.");
            using (ClientSessionContext.Push(session)) new CmdSetFPS { FPS = 73 }.Execute(null).GetAwaiter().GetResult();
            Assert(update(false, true) && session.OptionState.EffectiveFramesPerSecond == 73, "A bot-owned FPS command was overridden.");
            preferences.ThrottleInactiveClients = true;
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 15, "Explicit idle cap failed.");
            Assert(update(true, false) && session.OptionState.EffectiveFramesPerSecond == 73, "Returning to an explicit cap failed.");
            using (ClientSessionContext.Push(session)) new CmdSetFPS { FPS = 5 }.Execute(null).GetAwaiter().GetResult();
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 5, "Idle throttling increased a lower explicit rate.");
            Assert(update(true, true), "Realtime ownership handback failed.");
            using (ClientSessionContext.Push(session)) new CmdSetFPS { FPS = 73 }.Execute(null).GetAwaiter().GetResult();
            bridge.EchoRate = false; bridge.Response = null;
            Assert(!update(false, false) && LastApplied(session) == -1, "A failed idle cap was remembered as applied.");
            bridge.EchoRate = true;
            Assert(update(false, false) && session.OptionState.EffectiveFramesPerSecond == 15, "An idle cap could not retry after failure.");
            Assert(update(false, true) && session.OptionState.EffectiveFramesPerSecond == 73, "A retry lost the explicit restore rate.");
            session.OptionState.UseCustomFrameRate = false;
            Assert(SetRate(session, 30, false), "Re-entry fixture setup failed.");
            bridge.DuringCall = delegate { bridge.DuringCall = null; Assert(update(true, false), "A re-entered active policy failed."); };
            Assert(!update(false, false) && session.OptionState.EffectiveFramesPerSecond == 60,
                "A stale idle acknowledgement replaced a newer active preset.");
            preferences.UseActiveClientFrameRate = false;
            Assert(update(true, false) && session.OptionState.EffectiveFramesPerSecond == 30, "A re-entered preset lost its baseline.");
            bridge.DuringCall = delegate { bridge.DuringCall = null; Assert(update(true, false), "A re-entered restoration failed."); };
            Assert(!update(false, false) && session.OptionState.EffectiveFramesPerSecond == 30,
                "An in-flight idle cap won after a foreground return that otherwise needed no write.");
            typeof(Grimoire.Botting.ClientOptionState).GetProperty("EffectiveFramesPerSecond").SetValue(session.OptionState, (double?)17.5, null);
            calls = bridge.RateCalls;
            Assert(update(false, false) && bridge.RateCalls == calls && session.OptionState.EffectiveFramesPerSecond == 17.5,
                "An automatic integer policy changed a fractional baseline it could not restore exactly.");
        }
        Console.WriteLine("PASS: Ruffle idle/active policy restores acknowledged rates, protects realtime/legacy command ownership and retries failed caps.");
    }

    private static bool SetRate(ClientSession session, int rate, bool managed)
    {
        return (bool)typeof(ClientSession).GetMethod("TrySetFrameRate", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(session, new object[] { rate, managed });
    }

    private static GameBridgeStatus Parse(string json)
    {
        object[] arguments = { json, null };
        bool valid = (bool)typeof(GameBridgeStatus).GetMethod("TryParse", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, arguments);
        return valid ? (GameBridgeStatus)arguments[1] : null;
    }

    private static string Status(bool ruffle, int rate)
    {
        return "{\"protocol\":1,\"ready\":true,\"ruffle\":" + (ruffle ? "true" : "false")
            + ",\"byteLoaded\":" + (ruffle ? "true" : "false") + ",\"frameRate\":" + rate
            + ",\"assetBase\":\"https://game.aq.com/game/gamefiles/\"}";
    }

    private static void Assert(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private sealed class FakeBridge : IFlashBridge, IGameReadyBridge
    {
        public FakeBridge(GameEngineKind engine) { Engine = engine; }
        public GameEngineKind Engine { get; private set; }
        public AxShockwaveFlashObjects.AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public bool IsGameReady { get; private set; }
        public string Response;
        public bool EchoRate;
        public int RateCalls;
        public Action DuringCall;
        public event Action<int> SwfLoadProgress;
        public event Action<GameBridgeStatus> GameReady;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public void Progress(int value) { if (SwfLoadProgress != null) SwfLoadProgress(value); }
        public void Ready()
        {
            IsGameReady = true;
            if (GameReady != null) GameReady(Parse(Status(Engine == GameEngineKind.Ruffle, 30)));
        }
        public T Call<T>(string function, params object[] args)
        {
            if (function != "SetFrameRate") return default(T);
            RateCalls++;
            string response = EchoRate ? Status(Engine == GameEngineKind.Ruffle, Convert.ToInt32(args[0])) : Response;
            if (DuringCall != null) DuringCall();
            return (T)(object)response;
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

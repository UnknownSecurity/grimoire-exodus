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

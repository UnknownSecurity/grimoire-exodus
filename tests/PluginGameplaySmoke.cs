using AxShockwaveFlashObjects;
using Grimoire.Clients;
using Grimoire.Game.Data;
using Grimoire.PluginSdk;
using Grimoire.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class PluginGameplaySmoke
{
    public static Task Run()
    {
        var finished = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            using (var ui = new Form { ShowInTaskbar = false, Opacity = 0 })
            {
                ui.Shown += async (sender, args) =>
                {
                    try { await Check(ui); finished.SetResult(true); }
                    catch (Exception exception) { finished.SetException(exception); }
                    finally { ui.Close(); }
                };
                Application.Run(ui);
            }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.IsBackground = true; thread.Start();
        return finished.Task;
    }
    private static IPluginContext Context(Control ui, ClientSession session, CancellationToken token)
    {
        return (IPluginContext)Activator.CreateInstance(typeof(Root).Assembly.GetType("Grimoire.Tools.Plugins.PluginContext"),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { ui, session, false, "GameplaySmoke", (Action<string>)(message => { }), token }, null);
    }
    private static async Task Check(Form ui)
    {
        var bridge = new Bridge();
        using (var session = new ClientSession("Synthetic gameplay client", bridge, new Grimoire.Botting.Bot()))
        using (var lifetime = new CancellationTokenSource())
        {
            bridge.Session = session; bridge.Owner = Thread.CurrentThread.ManagedThreadId;
            session.MarkInitializing(); bridge.Ready(); session.GameState.IsLoggedIn = true; session.GameState.MapArea = "battleon-1";
            session.GameState.ShouldUseSkill = true; // Normal successful-login state.
            var context = Context(ui, session, lifetime.Token); var api = context.GetAutomation();
            using (var deadline = new CancellationTokenSource(1000))
                await api.Maps.JumpAsync("Wait", "Spawn", deadline.Token);
            Assert((await api.Maps.GetLocationAsync(CancellationToken.None)).Cell == "Enter", "Reserved jump cells were not normalized.");
            using (var deadline = new CancellationTokenSource(1000))
                await api.Maps.JumpAsync("Blank", "Spawn", deadline.Token);
            // Both destinations initially contain the other's name. An acknowledgement
            // must still wait for removal from the source, as with stackable items.
            var swap = api.Bank.SwapAsync("Sword", "Cape", CancellationToken.None);
            Assert(await Task.WhenAny(bridge.SwapSeen.Task, Task.Delay(2000)) == bridge.SwapSeen.Task, "Bank swap never reached the bridge.");
            await Task.Delay(100);
            Assert(!swap.IsCompleted, "Bank swap reported completion before either source item moved.");
            bridge.Inventory.RemoveAll(i => i.Name == "Sword"); bridge.Bank.RemoveAll(i => i.Name == "Cape");
            Assert(await Task.WhenAny(swap, Task.Delay(2000)) == swap, "Bank swap did not observe source movement.");
            await swap;
            await Expect<ArgumentException>(() => api.Bank.SwapAsync("Sword", "Sword", CancellationToken.None));
            session.GameState.ShouldUseSkill = false;
            await Expect<InvalidOperationException>(() => api.Combat.UseSkillAsync(1, CancellationToken.None));
            Assert(bridge.Skills == 0, "Suppressed skills reached the bridge.");
            session.GameState.ShouldUseSkill = true;
            await api.Combat.UseSkillAsync(1, CancellationToken.None);
            Assert(bridge.Skills == 1, "An available skill was not dispatched.");

            await Task.Run(() => api.Maps.JumpAsync("Training", "Spawn", CancellationToken.None));
            Assert(bridge.Cell == "Training", "Worker-thread action lost its captured client.");
            using (var cancelled = new CancellationTokenSource())
            {
                // A queued UI mutation must be abandoned before it can run.
                var queued = Task.Run(() => api.Maps.WalkAsync(12, 34, cancelled.Token));
                cancelled.Cancel();
                await Expect<OperationCanceledException>(() => queued);
                Assert(bridge.Walks == 0, "A cancelled queued action reached the bridge.");
            }
            // Block this test's own UI dispatcher while cancellation cleanup is queued.
            // No application UI or real client is involved.
            var kill = Task.Run(() => api.Combat.KillAsync("Training Golem", 10, CancellationToken.None));
            Assert(await Task.WhenAny(bridge.AttackSeen.Task, Task.Delay(2000)) == bridge.AttackSeen.Task, "Combat never acquired its test target.");
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                ui.BeginInvoke(new Action(() => { entered.Set(); release.Wait(5000); }));
                bool bounded = await Task.Run(async () =>
                {
                    try
                    {
                        if (!entered.Wait(3000)) return false;
                        lifetime.Cancel();
                        return await Task.WhenAny(kill, Task.Delay(2800)) == kill;
                    }
                    finally { release.Set(); }
                });
                Assert(bounded, "Combat cleanup ignored its deadline while the UI dispatcher was blocked.");
                await Expect<OperationCanceledException>(() => kill);
                await Task.Delay(50);
                Assert(bridge.CancelTargets == 0, "Expired combat cleanup ran later against the client.");
            }
            Assert(bridge.Calls > 0, "Production gameplay path never reached its bridge.");
        }
        Console.WriteLine("PASS: production SDK bridge dispatch, jump aliases, bank acknowledgements, cancellation and bounded combat cleanup.");
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static async Task Expect<T>(Func<Task> action) where T : Exception
    { try { await action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }

    private sealed class Bridge : IFlashBridge, IGameReadyBridge
    {
        public ClientSession Session;
        public int Owner, Calls, Walks, CancelTargets, Skills;
        public string Cell = "Enter";
        public bool Target;
        public readonly List<InventoryItem> Inventory = new List<InventoryItem>
        { new InventoryItem { Id = 1, Name = "Sword", Quantity = 1 }, new InventoryItem { Id = 2, Name = "Cape", Quantity = 1 } };
        public readonly List<InventoryItem> Bank = new List<InventoryItem>
        { new InventoryItem { Id = 1, Name = "Sword", Quantity = 1 }, new InventoryItem { Id = 2, Name = "Cape", Quantity = 1 } };
        public readonly TaskCompletionSource<bool> SwapSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> AttackSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Ready()
        {
            object[] args = { "{\"protocol\":1,\"ready\":true,\"ruffle\":false,\"byteLoaded\":true,\"frameRate\":30,\"assetBase\":\"https://game.aq.com/game/gamefiles/\"}", null };
            typeof(GameBridgeStatus).GetMethod("TryParse", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            IsGameReady = true; GameReady((GameBridgeStatus)args[1]);
        }
        public T Call<T>(string function, params object[] args)
        {
            Assert(Thread.CurrentThread.ManagedThreadId == Owner, "Gameplay bridge call ran outside the UI thread.");
            Assert(object.ReferenceEquals(ClientSessionContext.Current, Session), "Gameplay bridge call lost session ownership.");
            Calls++;
            object value = null;
            switch (function)
            {
                case "Cell": value = Cell; break;
                case "Pad": value = "Spawn"; break;
                case "GetCells": value = new[] { "Enter", "Training" }; break;
                case "Jump": Cell = (string)args[0]; break;
                case "WalkToPoint": Walks++; break;
                case "GetInventoryItems": value = Inventory.ToList(); break;
                case "GetBankItems": value = Bank.ToList(); break;
                case "BankSwap": SwapSeen.TrySetResult(true); break;
                case "IsBankLoaded": case "IsActionAvailable": case "IsMonsterAvailable": value = true; break;
                case "Health": value = 100; break;
                case "HasTarget": value = Target; break;
                case "AttackMonster": Target = true; AttackSeen.TrySetResult(true); break;
                case "UseSkill": Skills++; break;
                case "CancelTarget": CancelTargets++; Target = false; break;
            }
            return value == null ? default(T) : (T)value;
        }
        public T CallWithStringArguments<T>(string function, params string[] args) { return Call<T>(function, (object[])args); }
        public GameEngineKind Engine { get { return GameEngineKind.FlashActiveX; } }
        public AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public bool IsGameReady { get; private set; }
        public event Action<GameBridgeStatus> GameReady;
        public event Action<int> SwfLoadProgress { add { } remove { } }
        public event FlashBridgeCallHandler FlashCall { add { } remove { } }
        public event FlashBridgeErrorHandler FlashError { add { } remove { } }
        public object Call(string function, Type resultType, params object[] args) { return null; }
        public string CallString(string function, params object[] args) { return Call<string>(function, args); }
        public string CallGameFunction(string path, params object[] args) { return null; }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public T GetGameObject<T>(string path, T fallback = default(T)) { return fallback; }
        public void SetGameObject(string path, object value) { }
        public void LoadMovie(byte[] swf) { }
        public void Dispose() { }
    }
}

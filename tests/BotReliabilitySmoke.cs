using AxShockwaveFlashObjects;
using DarkUI.Controls;
using Grimoire.Botting;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Botting.Commands.Misc.Statements;
using Grimoire.Botting.Commands.Quest;
using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.Game.Data;
using Grimoire.Networking;
using Grimoire.Networking.Handlers;
using Grimoire.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class BotReliabilitySmoke
{
    private static readonly Type OperationContext = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.GameBridgeOperationContext", true);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            CheckJumpDestinations();
            CheckRestartExecution();
            CheckWaitCancellation();
            CheckBridgeFailureOwnership();
            CheckQueuedSelection();
            CheckQuestInitialization();
            CheckBotOptions();
            CheckCrowdedRoomReloads();
            CheckEquipment(GameEngineKind.FlashActiveX);
            CheckEquipment(GameEngineKind.Ruffle);
            CheckDrawing(args[0]);
            Console.WriteLine("PASS: command flow, quest initialization/cancellation, saved bot options, Provoke isolation, equipment and drawing ownership.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.GetBaseException().Message);
            Console.Error.WriteLine(exception.GetBaseException().StackTrace);
            return 1;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void CheckJumpDestinations()
    {
        Bot engine = new Bot { Configuration = new Configuration() };
        for (int i = 0; i < 6; i++) engine.Configuration.Commands.Add(new CmdBlank());
        CheckJump(engine, 3, CmdIndex.IndexCommand.Up, 3, 0);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Up, 2, 1);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Down, 2, 5);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Down, 1, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Goto, 0, 0);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Goto, 1, 1);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Goto, 5, 5);
        foreach (int invalid in new[] { -1, int.MinValue, 6, int.MaxValue })
            CheckJump(engine, 3, CmdIndex.IndexCommand.Goto, invalid, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Up, 4, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Down, 3, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Up, int.MaxValue, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Down, int.MaxValue, 4);
        CheckJump(engine, 3, CmdIndex.IndexCommand.Up, 0, 4);
        engine.Index = -1;
        Assert(engine.Index == -1, "A pending first-command destination was discarded.");
        engine.Index++;
        Assert(engine.Index == 0, "The first-command destination did not survive advancement.");
        engine.Index = int.MinValue;
        Assert(engine.Index == 0, "An invalid negative engine index was retained.");
    }

    private static void CheckJump(Bot engine, int start, CmdIndex.IndexCommand type, int value, int expectedNext)
    {
        engine.Index = start;
        new CmdIndex { Type = type, Index = value }.Execute(engine).GetAwaiter().GetResult();
        engine.Index++;
        Assert(engine.Index == expectedNext, "A jump selected an unexpected next command.");
    }

    private static void CheckRestartExecution()
    {
        using (ClientSession session = new ClientSession("Synthetic command client", new FakeBridge(), new Bot()))
        using (ClientSessionContext.Push(session))
        using (CancellationTokenSource cancellation = new CancellationTokenSource())
        {
            Bot engine = (Bot)session.BotEngine;
            int firstExecutions = 0;
            Configuration configuration = new Configuration { BotDelay = 1 };
            configuration.Commands.Add(new CallbackCommand(() => {
                if (++firstExecutions == 2) cancellation.Cancel();
            }));
            configuration.Commands.Add(new SilentRestartCommand());
            engine.Configuration = configuration;
            engine.IsRunning = true;
            session.GameState.IsLoggedIn = true;
            Type contextType = typeof(Bot).GetNestedType("BotRunContext", BindingFlags.NonPublic);
            object run = Activator.CreateInstance(contextType, new object[] { configuration });
            CancellationTokenSource runCancellation = (CancellationTokenSource)contextType.GetProperty("Cancellation").GetValue(run, null);
            using (cancellation.Token.Register(() => runCancellation.Cancel()))
            using (PushOperation(runCancellation.Token, session))
            {
                typeof(Bot).GetField("_currentRun", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(engine, run);
                Task execution = Task.Run(() => (Task)typeof(Bot).GetMethod("Activate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(engine, new[] { run }));
                if (!execution.Wait(2000))
                {
                    cancellation.Cancel();
                    Task.WhenAny(execution, Task.Delay(1000)).GetAwaiter().GetResult();
                    throw new InvalidOperationException("Restart never returned execution to the first command.");
                }
                Assert(firstExecutions == 2, "Restart skipped the first command.");
            }
            typeof(Bot).GetField("_currentRun", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(engine, null);
            engine.IsRunning = false;
            ((IDisposable)run).Dispose();
        }
    }

    private static IDisposable PushOperation(CancellationToken token, ClientSession session)
    {
        return (IDisposable)OperationContext.GetMethod("Push", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { token, session });
    }

    private static void CheckBridgeFailureOwnership()
    {
        using (ClientSession session = new ClientSession("Synthetic bridge ownership", new FakeBridge(), new Bot()))
        using (ClientSessionContext.Push(session))
        {
            Bot engine = (Bot)session.BotEngine;
            Type context = typeof(Bot).GetNestedType("BotRunContext", BindingFlags.NonPublic);
            FieldInfo current = typeof(Bot).GetField("_currentRun", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo fail = typeof(Bot).GetMethod("CancelForBridgeFailure", BindingFlags.Instance | BindingFlags.NonPublic);
            object oldRun = Activator.CreateInstance(context, new object[] { new Configuration() });
            object newRun = Activator.CreateInstance(context, new object[] { new Configuration() });
            var oldCancellation = (CancellationTokenSource)context.GetProperty("Cancellation").GetValue(oldRun, null);
            var newCancellation = (CancellationTokenSource)context.GetProperty("Cancellation").GetValue(newRun, null);
            try
            {
                current.SetValue(engine, newRun);
                engine.IsRunning = true;
                fail.Invoke(engine, new object[] { oldCancellation.Token, new TimeoutException("Synthetic busy runtime") });
                Assert(!newCancellation.IsCancellationRequested && engine.IsRunning, "An old bridge failure stopped a newer run.");
                fail.Invoke(engine, new object[] { CancellationToken.None, new TimeoutException("Synthetic UI read") });
                Assert(!newCancellation.IsCancellationRequested, "A UI timeout cancelled an unrelated bot.");
                fail.Invoke(engine, new object[] { newCancellation.Token, new TimeoutException("Synthetic busy runtime") });
                Assert(newCancellation.IsCancellationRequested && !engine.IsRunning, "A timed-out run continued after an uncertain game operation.");
            }
            finally
            {
                current.SetValue(engine, null);
                engine.IsRunning = false;
                ((IDisposable)oldRun).Dispose(); ((IDisposable)newRun).Dispose();
            }
        }
    }

    private static void CheckQueuedSelection()
    {
        using (ClientSession first = new ClientSession("Synthetic selection A", new FakeBridge(), new Bot()))
        using (ClientSession second = new ClientSession("Synthetic selection B", new FakeBridge(), new Bot()))
        using (ClientSessionContext.Push(first))
        using (BotManager editor = new BotManager())
        {
            IntPtr handle = editor.Handle;
            FieldInfo owner = typeof(BotManager).GetField("_boundSession", BindingFlags.Instance | BindingFlags.NonPublic);
            owner.SetValue(editor, first);
            editor.lstCommands.Items.Clear();
            editor.lstCommands.Items.AddRange(new object[] { "A", "B", "C" });
            Task.Run(() => editor.OnIndexChanged(2)).GetAwaiter().GetResult();
            editor.lstCommands.Items.Clear();
            Application.DoEvents();
            Assert(editor.lstCommands.SelectedIndex == -1, "A stale index was selected after the command list shrank.");
            editor.lstCommands.Items.AddRange(new object[] { "A", "B", "C" });
            Task.Run(() => editor.OnIndexChanged(1)).GetAwaiter().GetResult();
            owner.SetValue(editor, second);
            Application.DoEvents();
            Assert(editor.lstCommands.SelectedIndex == -1, "A previous client selected an entry in the new client's list.");
            editor.OnIndexChanged(int.MaxValue);
            owner.SetValue(editor, first);
            editor.lstSkills.Items.AddRange(new object[] { "1", "2", "3" });
            Task.Run(() => editor.OnSkillIndexChanged(2)).GetAwaiter().GetResult();
            editor.lstSkills.Items.Clear();
            Application.DoEvents();
            Assert(editor.lstSkills.SelectedIndex == -1, "A stale skill index was selected after its list shrank.");
        }
    }

    private static void CheckWaitCancellation()
    {
        using (ClientSession session = new ClientSession("Synthetic waiting client", new FakeBridge(), new Bot()))
        using (ClientSessionContext.Push(session))
        {
            foreach (bool finalDelay in new[] { false, true })
            using (CancellationTokenSource cancellation = new CancellationTokenSource())
            using (PushOperation(cancellation.Token, session))
            {
                Task wait = session.BotEngine.WaitUntil(() => finalDelay, () => true, 10, 5000, finalDelay ? 5000 : 0);
                cancellation.Cancel();
                AssertCancelled(wait, "A cancelled wait retained its original long delay.");
            }
            using (CancellationTokenSource cancellation = new CancellationTokenSource())
            using (PushOperation(cancellation.Token, session))
            {
                Task wait = session.BotEngine.WaitUntil(() => { cancellation.Cancel(); return true; }, () => true);
                AssertCancelled(wait, "Cancellation during a bridge read was ignored.");
            }
        }
    }

    private static void CheckQuestInitialization()
    {
        var bridge = new FakeBridge();
        using (var session = new ClientSession("Synthetic quest client", bridge, new Bot()))
        using (ClientSessionContext.Push(session))
        {
            var configuration = new Configuration();
            configuration.Commands.Add(new CmdAcceptQuest { Quest = new Quest { Id = 701 } });
            configuration.Commands.Add(new CmdAcceptQuest2 { QuestID = "702" });
            configuration.Commands.Add(new CmdAcceptQuest2 { QuestID = "[quest]" });
            configuration.Commands.Add(new CmdQuestlist { state = CmdQuestlist.State.Clear });
            configuration.Commands.Add(new CmdQuestAvailable { Value1 = "" });
            configuration.Quests.Add(new Quest { Id = 701 });
            configuration.Quests.Add(new Quest { Id = 703 });
            session.BotEngine.Configuration = configuration;
            session.BotEngine.GetBotQuests().GetAwaiter().GetResult();
            Assert(BotData.BotQuests.SequenceEqual(new[] { 701, 702, 703 }), "Quest discovery lost legacy models, literals or ordering.");
            configuration.Quests.Clear();
            Player.Quests.LoadedQuests.AddRange(new[] { new Quest { Id = 701 }, new Quest { Id = 702 } });
            session.BotEngine.LoadBotQuests().GetAwaiter().GetResult();
            Assert(bridge.QuestRequests == 0 && BotUtilities.HasLoadedQuests, "Cached quests were unnecessarily requested again.");

            configuration.Commands.Clear();
            for (int i = 0; i < 31; i++) configuration.Commands.Add(new CmdAcceptQuest2 { QuestID = (800 + i).ToString() });
            BotUtilities.HasLoadedQuests = false;
            session.BotEngine.IsRunning = true;
            bridge.LoadRequestedQuests = true;
            using (var cancellation = new CancellationTokenSource())
            using (PushOperation(cancellation.Token, session))
            {
                Task loading = session.BotEngine.LoadBotQuests();
                Assert(bridge.QuestRequests == 1 && !loading.IsCompleted, "Quest batching did not wait between requests.");
                cancellation.Cancel();
                AssertCancelled(loading, "Quest batching ignored its run cancellation.");
                Assert(bridge.QuestRequests == 1 && !BotUtilities.HasLoadedQuests, "Cancelled initialization sent another batch or marked quests ready.");
            }
            session.BotEngine.IsRunning = false;
        }
    }

    private static void CheckBotOptions()
    {
        using (var session = new ClientSession("Synthetic options client", new FakeBridge(), new Bot()))
        using (var other = new ClientSession("Synthetic independent client", new FakeBridge(), new Bot()))
        using (ClientSessionContext.Push(session))
        {
            var configuration = new Configuration { HidePlayers = true, DisableAnimations = true,
                InfiniteAttackRange = true, EnemyMagnet = true, SkipCutscenes = true, Untarget = true, WalkSpeed = 12 };
            session.BotEngine.Configuration = configuration;
            typeof(OptionsManager).GetMethod("Start", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { configuration });
            Assert(session.OptionState.HidePlayers && session.OptionState.DisableAnimations && session.OptionState.InfiniteRange
                && session.OptionState.EnemyMagnet && session.OptionState.SkipCutscenes && session.OptionState.Untarget
                && session.OptionState.WalkSpeed == 12, "Starting a GBot lost its saved performance options.");
            Task.Run(async () => {
                await new CmdToggleProvoke { Type = 1 }.Execute(session.BotEngine);
                Assert(OptionsManager.ProvokeMonsters, "Provoke did not enable for the owning client.");
                await new CmdToggleProvoke { Type = 2 }.Execute(session.BotEngine);
                Assert(!OptionsManager.ProvokeMonsters, "Provoke toggle did not disable for the owning client.");
            }).GetAwaiter().GetResult();
            Assert(!other.OptionState.HidePlayers && !other.OptionState.DisableAnimations && !other.OptionState.ProvokeMonsters,
                "A bot option command changed another client.");
            OptionsManager.Stop();
        }
    }

    private static void CheckCrowdedRoomReloads()
    {
        foreach (GameEngineKind kind in new[] { GameEngineKind.Ruffle, GameEngineKind.FlashActiveX })
        {
            var bridge = new FakeBridge { EngineValue = kind };
            using (var session = new ClientSession("Synthetic reload client", bridge))
            using (ClientSessionContext.Push(session))
            {
                // Hold login false so the settings worker cannot race this
                // ingress-only assertion. Reload intent must still be retained.
                session.OptionState.HidePlayers = true;
                var handler = new HandlerXtCellJoin();
                for (int i = 0; i < 40; i++) handler.Handle(new XtMessage("%xt%moveToCell%"));
                Assert(bridge.HideRequests == (kind == GameEngineKind.Ruffle ? 0 : 40),
                    "Ruffle reload bursts performed inline avatar scans or changed Flash behavior.");
                Assert(session.OptionState.HidePlayers, "A reload discarded the requested visibility option.");
            }
        }
    }

    private static void AssertCancelled(Task task, string message)
    {
        Assert(Task.WhenAny(task, Task.Delay(1000)).GetAwaiter().GetResult() == task, message);
        try { task.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void CheckEquipment(GameEngineKind engineKind)
    {
        FakeBridge firstBridge = new FakeBridge { EngineValue = engineKind };
        FakeBridge otherBridge = new FakeBridge { EngineValue = engineKind };
        using (ClientSessionManager manager = new ClientSessionManager(2, true))
        {
            ClientSession first = new ClientSession("Synthetic equip client", firstBridge, new Bot());
            ClientSession other = new ClientSession("Synthetic other client", otherBridge, new Bot());
            manager.Add(first);
            manager.Add(other);
            first.GameState.IsLoggedIn = true;
            other.GameState.IsLoggedIn = true;
            InventoryItem captured = new InventoryItem { Id = 17, Name = "Synthetic sword", Category = "Sword" };
            Task equip;
            using (ClientSessionContext.Push(first)) equip = captured.Equip();
            manager.SetActive(other);
            Assert(equip.Wait(2500), "Equip did not recognize a replacement inventory snapshot.");
            Assert(firstBridge.EquipRequests == 1 && firstBridge.InventoryReads >= 2, "Equip did not wait for fresh inventory acknowledgement.");
            Assert(!captured.IsEquipped, "The synthetic captured item unexpectedly mutated.");
            Assert(otherBridge.EquipRequests == 0 && otherBridge.InventoryReads == 0, "Equip crossed into a newly selected client.");

            using (CancellationTokenSource cancellation = new CancellationTokenSource())
            using (ClientSessionContext.Push(first))
            using (PushOperation(cancellation.Token, first))
            {
                int writes = firstBridge.EquipRequests;
                firstBridge.During = name => { if (name == "IsActionAvailable") cancellation.Cancel(); };
                AssertCancelled(captured.Equip(), "Equip ignored cancellation during its lock read.");
                Assert(firstBridge.EquipRequests == writes, "Cancelled equip sent a new request.");
                firstBridge.During = null;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int flags);

    private static void CheckDrawing(string outputDirectory)
    {
        // Exercise the drawing boundary without constructing the application or
        // loading settings, accounts, plugins or any user bot directory.
        BotManager renderer = (BotManager)FormatterServices.GetUninitializedObject(typeof(BotManager));
        GC.SuppressFinalize(renderer);
        MethodInfo draw = typeof(BotManager).GetMethod("lstCommands_DrawItem", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo segment = typeof(BotManager).GetMethod("DrawString", BindingFlags.Instance | BindingFlags.NonPublic);
        using (ListBox list = new ListBox())
        using (DarkCheckBox colorful = new DarkCheckBox())
        using (Font font = new Font("Arial", 10))
        using (Bitmap preview = new Bitmap(960, 620))
        using (Graphics graphics = Graphics.FromImage(preview))
        {
            renderer.lstCommands = list;
            renderer.CurrentColors = new Dictionary<string, Color>();
            renderer.CurrentCentered = new Dictionary<string, bool>();
            renderer.colorfulCommands = colorful;
            list.Items.AddRange(new object[] {
                new RenderCommand(), new CmdDelay { Delay = 123 },
                new CmdBlank2 { Text = "[RGB]Synthetic gradient" },
                new CmdBlank2 { Text = "[120,80,200]Synthetic color" },
                new CmdBlank3 { Text = "Synthetic ARGB", Alpha = 255, R = 80, G = 140, B = 220 },
                new CmdBlank2 { Text = "Synthetic (TROLL)" },
                new CmdBlank2 { Text = "[invalid]" }, new CmdIndex { Index = 2 }
            });
            foreach (object item in list.Items)
            {
                string key = item.GetType().Name.Replace("Cmd", "");
                renderer.CurrentColors[key] = Color.White;
                renderer.CurrentCentered[key] = false;
            }
            foreach (string key in new[] { "Variable", "ExtendedVariable", "Index" }) renderer.CurrentColors[key] = Color.Silver;
            using (StringFormat borrowed = new StringFormat { Alignment = StringAlignment.Center })
            {
                segment.Invoke(renderer, new object[] { graphics, "Synthetic", font, Brushes.Black, new RectangleF(0, 0, 300, 40), borrowed });
                Assert(borrowed.Alignment == StringAlignment.Center, "Drawing mutated a borrowed text format.");
            }
            colorful.Checked = true;
            PaintRows(renderer, draw, graphics, font);
            int handlesBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            for (int i = 0; i < 300; i++) PaintRows(renderer, draw, graphics, font);
            int handlesAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            Assert(handlesAfter - handlesBefore <= 16, "Drawing resources grew during repeated command rendering.");
            foreach (bool light in new[] { false, true })
            {
                graphics.Clear(light ? Color.WhiteSmoke : Color.FromArgb(35, 35, 40));
                list.BackColor = light ? Color.WhiteSmoke : Color.FromArgb(35, 35, 40);
                list.ForeColor = light ? Color.Black : Color.Gainsboro;
                foreach (string key in renderer.CurrentColors.Keys.ToArray()) renderer.CurrentColors[key] = light ? Color.Black : Color.Gainsboro;
                PaintRows(renderer, draw, graphics, font);
                renderer.CurrentCentered["Delay"] = true;
                PaintRows(renderer, draw, graphics, font);
                renderer.CurrentCentered["Delay"] = false;
                colorful.Checked = false;
                draw.Invoke(renderer, new object[] { list, new DrawItemEventArgs(graphics, font, new Rectangle(0, 500, 960, 40), 1, DrawItemState.Default, list.ForeColor, list.BackColor) });
                colorful.Checked = true;
                preview.Save(Path.Combine(outputDirectory, light ? "bot-render-light.png" : "bot-render-dark.png"));
            }
        }
    }

    private static void PaintRows(BotManager renderer, MethodInfo draw, Graphics graphics, Font font)
    {
        for (int i = 0; i < renderer.lstCommands.Items.Count; i++)
            draw.Invoke(renderer, new object[] { renderer.lstCommands, new DrawItemEventArgs(graphics, font, new Rectangle(0, i * 55, 960, 48), i, DrawItemState.Default, renderer.lstCommands.ForeColor, renderer.lstCommands.BackColor) });
    }

    private sealed class CallbackCommand : CmdBlank2, IBotCommand
    {
        private readonly Action callback;
        public CallbackCommand(Action callback) { this.callback = callback; Text = "Synthetic command: one, two, three"; }
        Task IBotCommand.Execute(IBotEngine instance) { if (callback != null) callback(); return Task.CompletedTask; }
    }

    private sealed class SilentRestartCommand : CmdBlank2, IBotCommand
    {
        Task IBotCommand.Execute(IBotEngine instance) { return new CmdRestart().Execute(instance); }
    }

    private sealed class RenderCommand : IBotCommand
    {
        public Task Execute(IBotEngine instance) { return Task.CompletedTask; }
        public override string ToString() { return "Synthetic command: one, two, three"; }
    }

    private sealed class FakeBridge : IFlashBridge
    {
        internal GameEngineKind EngineValue = GameEngineKind.FlashActiveX;
        internal int EquipRequests, InventoryReads, QuestRequests, HideRequests;
        internal bool LoadRequestedQuests;
        internal Action<string> During;
        public T Call<T>(string function, params object[] args)
        {
            if (During != null) During(function);
            object value = null;
            if (function == "Health") value = 100;
            if (function == "IsActionAvailable") value = true;
            if (function == "Equip") EquipRequests++;
            if (function == "DestroyPlayers") HideRequests++;
            if (function == "GetQuests")
            {
                QuestRequests++;
                if (LoadRequestedQuests)
                    foreach (string id in ((string)args[0]).Split(',')) Player.Quests.LoadedQuests.Add(new Quest { Id = int.Parse(id) });
            }
            if (function == "GetInventoryItems")
            {
                InventoryReads++;
                value = new List<InventoryItem> { new InventoryItem { Id = 17, Category = "Sword", IsEquipped = EquipRequests > 0 && InventoryReads >= 2 } };
            }
            return value == null ? default(T) : (T)value;
        }
        public GameEngineKind Engine { get { return EngineValue; } }
        public AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public event Action<int> SwfLoadProgress;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public T CallWithStringArguments<T>(string function, params string[] args) { return Call<T>(function, args); }
        public object Call(string function, Type type, params object[] args) { return null; }
        public string CallString(string function, params object[] args) { return Call<string>(function, args); }
        public string CallGameFunction(string path, params object[] args) { return null; }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public T GetGameObject<T>(string path, T fallback = default(T)) { return fallback; }
        public void SetGameObject(string path, object value) { }
        public void LoadMovie(byte[] swf) { }
        public void Dispose() { SwfLoadProgress = null; FlashCall = null; FlashError = null; }
    }
}

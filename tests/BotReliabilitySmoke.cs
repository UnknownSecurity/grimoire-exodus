using AxShockwaveFlashObjects;
using DarkUI.Controls;
using Grimoire.Botting;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.Game.Data;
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
            CheckEquipment(GameEngineKind.FlashActiveX);
            CheckEquipment(GameEngineKind.Ruffle);
            CheckDrawing(args[0]);
            Console.WriteLine("PASS: command destinations, restart execution, owned wait cancellation, fresh equipment acknowledgement, client isolation and drawing ownership.");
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
        internal int EquipRequests, InventoryReads;
        internal Action<string> During;
        public T Call<T>(string function, params object[] args)
        {
            if (During != null) During(function);
            object value = null;
            if (function == "Health") value = 100;
            if (function == "IsActionAvailable") value = true;
            if (function == "Equip") EquipRequests++;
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

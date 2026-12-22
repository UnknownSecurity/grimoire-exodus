using Grimoire.PluginSdk;
using Grimoire.UI;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal static class PluginSdkSmoke
{
    private static readonly Assembly Client = typeof(Root).Assembly;
    private static int Main(string[] args)
    {
        try
        {
            Run(args[0]).GetAwaiter().GetResult();
            Console.WriteLine("PASS: SDK capability compatibility, waits, cancellation, sequential observation, detached snapshots, bounded storage and Studio monitor self-test.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    private static IPluginContext Context(CancellationToken token)
    {
        return (IPluginContext)Activator.CreateInstance(Client.GetType("Grimoire.Tools.Plugins.PluginContext"),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { null, null, true, "SdkSmoke", (Action<string>)(message => { }), token }, null);
    }

    private static async Task Run(string scratch)
    {
        var context = Context(CancellationToken.None);
        var services = context.GetServices();
        Assert(context.ApiVersion == "1.1" && typeof(IPlugin).Assembly.GetName().Version.ToString() == "1.0.0.0", "SDK identity or reported version changed incorrectly.");
        var game = await context.WaitForGameAsync(state => state.IsReady && state.IsLoggedIn, TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert(game.Engine == "Simulated" && game.SessionId == null && game.ObservedAtUtc != default(DateTimeOffset), "Game snapshot is invalid.");
        game.Engine = "mutated";
        Assert((await services.Game.GetSnapshotAsync(CancellationToken.None)).Engine == "Simulated", "Game snapshot was shared.");
        var bot = await context.Bot.GetSnapshotAsync(); bot.IsRunning = true; bot.CommandCount = 0;
        Assert(!(await context.Bot.GetSnapshotAsync()).IsRunning && (await context.Bot.GetSnapshotAsync()).CommandCount == 3, "Bot snapshot was shared.");
        await context.Bot.StartAsync();
        await context.WaitForBotAsync(state => state.IsRunning, TimeSpan.FromSeconds(1), CancellationToken.None);
        await context.Bot.PauseAsync();
        Assert(!(await context.Bot.GetSnapshotAsync()).IsRunning, "Pause simulation failed.");
        await context.Bot.ResumeAsync(); await context.Bot.StopAsync();

        await Expect<TimeoutException>(() => context.WaitForBotAsync(state => state.IsRunning, TimeSpan.FromMilliseconds(150), CancellationToken.None, 100));
        await Expect<ArgumentOutOfRangeException>(() => context.WaitForBotAsync(state => true, TimeSpan.Zero, CancellationToken.None));
        await Expect<ArgumentOutOfRangeException>(() => context.ObserveBotAsync((state, token) => Task.CompletedTask, 0, CancellationToken.None));
        await Expect<InvalidOperationException>(() => context.WaitForBotAsync(state => { throw new InvalidOperationException(); }, TimeSpan.FromSeconds(1), CancellationToken.None));

        // A context compiled against the original interfaces needs no new members.
        var old = new OldContext();
        await Expect<NotSupportedException>(() => Task.FromResult(old.GetServices()));
        await old.WaitForBotAsync(state => !state.IsRunning, TimeSpan.FromSeconds(1), CancellationToken.None);
        old.Hang = true;
        var elapsed = Stopwatch.StartNew();
        await Expect<TimeoutException>(() => old.WaitForBotAsync(state => true, TimeSpan.FromMilliseconds(150), CancellationToken.None, 100));
        Assert(elapsed.Elapsed < TimeSpan.FromSeconds(2), "A hung snapshot bypassed the deadline.");
        using (var cancel = new CancellationTokenSource(50))
            await Expect<OperationCanceledException>(() => old.WaitForBotAsync(state => true, TimeSpan.FromSeconds(2), cancel.Token));
        old.Hang = false; old.HangDelay = true;
        await Expect<TimeoutException>(() => old.WaitForBotAsync(state => state.IsRunning, TimeSpan.FromMilliseconds(150), CancellationToken.None, 100));

        int samples = 0, active = 0, maximum = 0;
        using (var cancel = new CancellationTokenSource())
        {
            await Expect<OperationCanceledException>(() => context.ObserveBotAsync(async (state, token) =>
            {
                active++; maximum = Math.Max(active, maximum); samples++;
                await Task.Delay(120, token); active--;
                if (samples == 2) cancel.Cancel();
            }, 100, cancel.Token));
        }
        Assert(samples == 2 && maximum == 1 && active == 0, "Observation queued or overlapped callbacks.");

        await CheckStorage(services.Storage);
        Assert(!Directory.Exists(scratch), "Simulated storage touched disk.");
        var disk = (IPluginStorage)Activator.CreateInstance(Client.GetType("Grimoire.Tools.Plugins.PluginStorage"),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { scratch, false, CancellationToken.None }, null);
        await CheckStorage(disk);
        File.WriteAllBytes(Path.Combine(scratch, "large.txt"), new byte[PluginStorageLimits.MaximumBytes + 1]);
        await Expect<InvalidDataException>(() => disk.ReadTextAsync("large.txt", CancellationToken.None));
        Assert(Directory.GetFiles(scratch, "*.tmp").Length == 0, "Atomic storage left temporary files.");

        using (var lifetime = new CancellationTokenSource())
        {
            var cancelled = Context(lifetime.Token);
            var delay = cancelled.DelayAsync(10000, CancellationToken.None);
            var wait = cancelled.WaitForBotAsync(state => state.IsRunning, TimeSpan.FromSeconds(5), CancellationToken.None);
            lifetime.Cancel();
            await Expect<OperationCanceledException>(() => delay);
            await Expect<OperationCanceledException>(() => wait);
            await Expect<OperationCanceledException>(() => cancelled.Bot.GetSnapshotAsync());
            await Expect<OperationCanceledException>(() => cancelled.Bot.StartAsync());
            await Expect<OperationCanceledException>(() => cancelled.Bot.LoadAsync("synthetic.gbot"));
            await Expect<OperationCanceledException>(() => cancelled.GetServices().Game.GetSnapshotAsync(CancellationToken.None));
            await Expect<OperationCanceledException>(() => cancelled.GetServices().Storage.WriteTextAsync("cancelled.txt", "value", CancellationToken.None));
        }
        await StudioTest();
    }

    private static async Task CheckStorage(IPluginStorage storage)
    {
        Assert(await storage.ReadTextAsync("missing.txt", CancellationToken.None) == null, "Missing storage key must return null.");
        await storage.WriteTextAsync("value.txt", "first", CancellationToken.None);
        await storage.WriteTextAsync("value.txt", "updated \u03bb", CancellationToken.None);
        Assert(await storage.ReadTextAsync("value.txt", CancellationToken.None) == "updated \u03bb", "Atomic overwrite or UTF-8 round trip failed.");
        await storage.WriteTextAsync("limit.txt", new string('x', PluginStorageLimits.MaximumBytes), CancellationToken.None);
        await Expect<ArgumentException>(() => storage.WriteTextAsync("limit.txt", new string('\u03bb', PluginStorageLimits.MaximumBytes), CancellationToken.None));
        foreach (string key in new[] { "../escape", "folder/file", "C:\\escape", "CON.txt", "nul", "value.txt.", "name:stream", new string('x', 65) })
            await Expect<ArgumentException>(() => storage.WriteTextAsync(key, "value", CancellationToken.None));
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            await Expect<OperationCanceledException>(() => storage.WriteTextAsync("value.txt", "changed", cancelled.Token));
            await Expect<OperationCanceledException>(() => storage.ReadTextAsync("value.txt", cancelled.Token));
            await Expect<OperationCanceledException>(() => storage.DeleteAsync("value.txt", cancelled.Token));
        }
        Assert(await storage.ReadTextAsync("value.txt", CancellationToken.None) == "updated \u03bb", "Cancelled writes modified storage.");
        await storage.DeleteAsync("value.txt", CancellationToken.None);
        Assert(await storage.ReadTextAsync("value.txt", CancellationToken.None) == null, "Delete failed.");
    }

    private static async Task StudioTest()
    {
        // Exercise the exact bundled source through Studio's asynchronous compile/Test flow.
        Type examples = Client.GetType("Grimoire.Tools.Plugins.PluginExamples");
        string source = (string)examples.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "BotRunMonitor" });
        Type type = Client.GetType("Grimoire.Tools.Plugins.PluginStudio");
        using (var studio = (IDisposable)Activator.CreateInstance(type, new object[] { null }))
        {
            var build = (JObject)type.GetMethod("Build").Invoke(studio, new object[] { "BotRunMonitor", source });
            string id = (string)build["buildId"];
            var clock = Stopwatch.StartNew();
            JObject status;
            do
            {
                await Task.Delay(25);
                status = (JObject)type.GetMethod("BuildStatus").Invoke(studio, new object[] { id });
                Assert(clock.Elapsed < TimeSpan.FromSeconds(20), "Studio build did not finish.");
            } while (!(bool)status["complete"]);
            Assert((bool)status["success"], "Monitor did not compile: " + status["diagnostics"]);
            type.GetMethod("Start").Invoke(studio, new object[] { id, null, true });
            do
            {
                await Task.Delay(25);
                status = (JObject)type.GetMethod("Status").Invoke(studio, null);
                Assert(clock.Elapsed < TimeSpan.FromSeconds(25), "Studio self-test did not finish.");
            } while ((string)status["state"] == "Running" || (string)status["state"] == "Stopping");
            Assert((string)status["state"] == "Completed", "Studio monitor self-test failed: " + status["output"]);

            object[] export = { id, null };
            byte[] bytes = (byte[])type.GetMethod("GetAssembly").Invoke(studio, export);
            var plugin = (IPlugin)Client.GetType("Grimoire.Tools.Plugins.PluginStudio")
                .GetMethod("CreatePlugin", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { Assembly.Load(bytes) });
            using (plugin)
            using (var monitorContext = new MonitorContext())
            {
                plugin.Initialize(monitorContext);
                await Expect<OperationCanceledException>(() => plugin.RunAsync(monitorContext.LifetimeToken));
                Assert(monitorContext.Reads == 4 && monitorContext.Controls == 0, "Monitor did not observe independently of bot control.");
                string summary = await monitorContext.Storage.ReadTextAsync("last-session.txt", CancellationToken.None);
                Assert(summary != null && summary.Contains("Samples:") && !summary.Contains("SyntheticName"), "Monitor summary is missing or includes bot identity.");
            }
        }
    }

    private static async Task Expect<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    private sealed class MonitorContext : IPluginContext, IPluginServices, IBotService, IDisposable
    {
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly IPluginContext inner = Context(CancellationToken.None);
        public int Reads, Controls;
        public string ApiVersion { get { return "1.1"; } }
        public bool IsTestMode { get { return false; } }
        public Guid? SessionId { get { return null; } }
        public string DataDirectory { get { throw new Exception("Monitor must use storage services."); } }
        public IBotService Bot { get { return this; } }
        public CancellationToken LifetimeToken { get { return cancellation.Token; } }
        public IGameStateService Game { get { return inner.GetServices().Game; } }
        public IPluginStorage Storage { get { return inner.GetServices().Storage; } }
        public void Log(string message) { Assert(!message.Contains("SyntheticName"), "Monitor logged bot identity."); }
        public Task DelayAsync(int milliseconds, CancellationToken token)
        {
            if (Reads == 4) cancellation.Cancel();
            return Task.Delay(1, token);
        }
        public Task<BotSnapshot> GetSnapshotAsync()
        {
            Reads++;
            return Task.FromResult(new BotSnapshot { Name = "SyntheticName", IsRunning = Reads < 4, CommandIndex = Reads - 1, CommandCount = 4 });
        }
        private Task Control() { Controls++; throw new Exception("Monitor attempted bot control."); }
        public Task LoadAsync(string path) { return Control(); }
        public Task StartAsync() { return Control(); }
        public Task StopAsync() { return Control(); }
        public Task PauseAsync() { return Control(); }
        public Task ResumeAsync() { return Control(); }
        public void Dispose() { cancellation.Dispose(); }
    }

    private sealed class OldContext : IPluginContext, IBotService
    {
        public bool Hang, HangDelay;
        public string ApiVersion { get { return "1.0"; } }
        public bool IsTestMode { get { return true; } }
        public Guid? SessionId { get { return null; } }
        public string DataDirectory { get { throw new NotSupportedException(); } }
        public IBotService Bot { get { return this; } }
        public void Log(string message) { }
        public Task DelayAsync(int milliseconds, CancellationToken token) { return HangDelay ? new TaskCompletionSource<bool>().Task : Task.Delay(milliseconds, token); }
        public Task<BotSnapshot> GetSnapshotAsync() { return Hang ? new TaskCompletionSource<BotSnapshot>().Task : Task.FromResult(new BotSnapshot()); }
        public Task LoadAsync(string path) { return Task.CompletedTask; }
        public Task StartAsync() { return Task.CompletedTask; }
        public Task StopAsync() { return Task.CompletedTask; }
        public Task PauseAsync() { return Task.CompletedTask; }
        public Task ResumeAsync() { return Task.CompletedTask; }
    }
}

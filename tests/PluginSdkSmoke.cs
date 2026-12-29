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
        Assert(context.ApiVersion == "1.2" && typeof(IPlugin).Assembly.GetName().Version.ToString() == "1.0.0.0", "SDK identity or reported version changed incorrectly.");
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
        await GameplayTest();
        await OfficialPluginsTest();
        await NativeUiTest();
        await PluginGameplaySmoke.Run();
    }

    private static Task NativeUiTest()
    {
        var completion = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            using (var host = new System.Windows.Forms.Form { ShowInTaskbar = false, Opacity = 0 })
            {
                host.Shown += async (sender, args) =>
                {
                    try
                    {
                        using (var lifetime = new CancellationTokenSource())
                        {
                            var ui = (IPluginUiService)Activator.CreateInstance(Client.GetType("Grimoire.Tools.Plugins.PluginUiService"),
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                                new object[] { host, false, lifetime.Token }, null);
                            int owner = Thread.CurrentThread.ManagedThreadId;
                            foreach (bool light in new[] { false, true })
                            {
                                Root.LightMode = light;
                                var themed = await ui.ShowAsync("Theme smoke", () => PluginUi.Panel(PluginUi.Label("Readable label"),
                                    new System.Windows.Forms.TextBox { Text = "Readable input" },
                                    new System.Windows.Forms.NumericUpDown(), PluginUi.Toggle("Readable toggle", false, (s, e) => { }),
                                    PluginUi.Button("Readable button", (s, e) => { })), CancellationToken.None);
                                await themed.UpdateAsync(control =>
                                {
                                    foreach (System.Windows.Forms.Control child in control.Controls)
                                        Assert(Contrast(child.ForeColor, child.BackColor) >= 4.5, "Plugin control text lost theme contrast.");
                                    control.Controls.Add(PluginUi.Label("Added after opening"));
                                }, CancellationToken.None);
                                await themed.UpdateAsync(control => Assert(Contrast(control.Controls[control.Controls.Count - 1].ForeColor,
                                    control.Controls[control.Controls.Count - 1].BackColor) >= 4.5, "New plugin content lost theme contrast."), CancellationToken.None);
                                await themed.CloseAsync();
                            }
                            Root.LightMode = false;
                            var window = await Task.Run(() => ui.ShowAsync("SDK UI smoke", () =>
                            {
                                Assert(Thread.CurrentThread.ManagedThreadId == owner, "UI factory ran on a worker thread.");
                                return PluginUi.Panel(PluginUi.Label("Synthetic UI"));
                            }, CancellationToken.None));
                            await Task.Run(() => window.UpdateAsync(control =>
                            {
                                Assert(Thread.CurrentThread.ManagedThreadId == owner, "UI update ran on a worker thread.");
                                control.Controls[0].Text = "Updated";
                            }, CancellationToken.None));
                            var disposedWindow = await ui.ShowAsync("Dispose smoke", () => PluginUi.Panel(), CancellationToken.None);
                            await disposedWindow.UpdateAsync(control => control.FindForm().Dispose(), CancellationToken.None);
                            Assert(await Task.WhenAny(disposedWindow.Closed, Task.Delay(1000)) == disposedWindow.Closed, "Disposing native UI did not complete Closed.");
                            lifetime.Cancel();
                            Assert(await Task.WhenAny(window.Closed, Task.Delay(3000)) == window.Closed, "Lifetime cancellation did not close native UI.");
                            await window.CloseAsync();
                            await Expect<OperationCanceledException>(() => ui.ShowAsync("Cancelled", () => { throw new Exception("Cancelled factory executed."); }, CancellationToken.None));
                        }
                        using (var uncreated = new System.Windows.Forms.Form())
                        {
                            var unavailable = (IPluginUiService)Activator.CreateInstance(Client.GetType("Grimoire.Tools.Plugins.PluginUiService"),
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                                new object[] { uncreated, false, CancellationToken.None }, null);
                            await Expect<InvalidOperationException>(() => Task.Run(() => unavailable.ShowAsync("No dispatcher", () =>
                                { throw new Exception("A factory without a UI dispatcher executed."); }, CancellationToken.None)));
                        }
                        Console.WriteLine("PASS: native SDK UI dark/light text contrast, factory/update thread affinity and automatic lifetime closure.");
                        completion.TrySetResult(true);
                    }
                    catch (Exception exception) { completion.TrySetException(exception); }
                    finally { host.Close(); }
                };
                System.Windows.Forms.Application.Run(host);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return completion.Task;
    }

    private static double Contrast(System.Drawing.Color first, System.Drawing.Color second)
    {
        Func<System.Drawing.Color, double> luminance = color =>
        {
            Func<byte, double> linear = channel => { double value = channel / 255.0; return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4); };
            return .2126 * linear(color.R) + .7152 * linear(color.G) + .0722 * linear(color.B);
        };
        double a = luminance(first), b = luminance(second);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }
    private static async Task GameplayTest()
    {
        var engine = new Grimoire.Botting.Bot();
        var busy = Client.GetType("Grimoire.Tools.Plugins.PluginContext").GetMethod("IsBotBusy", BindingFlags.Static | BindingFlags.NonPublic);
        Assert(!(bool)busy.Invoke(null, new object[] { engine }), "A fresh bot was reported busy.");
        var runField = typeof(Grimoire.Botting.Bot).GetField("_currentRun", BindingFlags.Instance | BindingFlags.NonPublic);
        var draining = Activator.CreateInstance(runField.FieldType, new object[] { new Grimoire.Botting.Configuration() });
        try
        {
            runField.SetValue(engine, draining);
            Assert(!engine.IsRunning && (bool)busy.Invoke(null, new object[] { engine }), "A stopped but draining GBot was allowed to overlap plugin gameplay.");
        }
        finally { runField.SetValue(engine, null); ((IDisposable)draining).Dispose(); }
        var context = Context(CancellationToken.None);
        var api = context.GetAutomation();
        await Expect<NotSupportedException>(() => Task.FromResult(new OldContext().GetAutomation()));
        var items = await api.Items.GetInventoryAsync(CancellationToken.None);
        items[0].Name = "changed";
        Assert((await api.Items.GetInventoryAsync(CancellationToken.None))[0].Name == "Training Sword", "Item snapshots are shared.");
        await api.Options.SetAsync(ClientOption.UntargetSelf, true, CancellationToken.None);
        Assert(await api.Options.GetAsync(ClientOption.UntargetSelf, CancellationToken.None), "Untarget self failed.");
        Assert(!await Context(CancellationToken.None).GetAutomation().Options.GetAsync(ClientOption.UntargetSelf, CancellationToken.None), "Options leaked across contexts.");
        await api.Options.SetWalkSpeedAsync(42, CancellationToken.None);
        Assert(await api.Options.GetWalkSpeedAsync(CancellationToken.None) == 42, "Custom walk speed failed.");
        await api.Options.SetAsync(ClientOption.FastWalk, false, CancellationToken.None);
        Assert(await api.Options.GetWalkSpeedAsync(CancellationToken.None) == 8, "Disabling fast walk did not restore normal speed.");
        await Expect<ArgumentOutOfRangeException>(() => api.Options.SetWalkSpeedAsync(101, CancellationToken.None));
        await Expect<ArgumentOutOfRangeException>(() => api.Options.GetAsync((ClientOption)999, CancellationToken.None));
        await Expect<ArgumentException>(() => api.Maps.JoinAsync("invalid%map", "Enter", "Spawn", CancellationToken.None));
        await Expect<ArgumentOutOfRangeException>(() => api.Combat.KillAsync("Training Golem", 0, CancellationToken.None));
        await Expect<ArgumentOutOfRangeException>(() => api.Combat.UseSkillAsync(6, CancellationToken.None));
        await Expect<InvalidOperationException>(() => api.Bank.DepositAsync("Missing", CancellationToken.None));
        await context.Bot.StartAsync();
        await Expect<InvalidOperationException>(() => api.Maps.JumpAsync("Training", "Spawn", CancellationToken.None));
        await context.Bot.StopAsync();
        using (var cancel = new CancellationTokenSource())
        {
            var cancelled = Context(cancel.Token).GetAutomation();
            cancel.Cancel();
            await Expect<OperationCanceledException>(() => cancelled.Maps.JoinAsync("battleon", "Enter", "Spawn", CancellationToken.None));
            await Expect<OperationCanceledException>(() => cancelled.Options.SetAsync(ClientOption.FastWalk, true, CancellationToken.None));
            await Expect<OperationCanceledException>(() => cancelled.Bank.LoadAsync(CancellationToken.None));
            await Expect<OperationCanceledException>(() => cancelled.Items.GetInventoryAsync(CancellationToken.None));
            await Expect<OperationCanceledException>(() => cancelled.BotControl.StartAsync(CancellationToken.None));
        }
        Console.WriteLine("PASS: SDK 1.2 gameplay simulation, detached items, option isolation, input validation, bot ownership and lifetime cancellation.");
    }

    private static async Task OfficialPluginsTest()
    {
        foreach (string name in new[] { "OfficialControlCenter", "OfficialMcp" })
        {
            string source = (string)Client.GetType("Grimoire.Tools.Plugins.PluginExamples")
                .GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { name });
            // Deliberately omit the Grimoire executable from references: official plugins consume the SDK.
            var build = Grimoire.PluginRuntime.PluginCompiler.Compile(name, source, new[] { typeof(JObject).Assembly.Location });
            Assert(build.Success, name + " failed SDK-only compilation: " + Newtonsoft.Json.JsonConvert.SerializeObject(build.Diagnostics));
            var assembly = Assembly.Load(build.Assembly);
            using (var plugin = (IPlugin)Client.GetType("Grimoire.Tools.Plugins.PluginStudio")
                .GetMethod("CreatePlugin", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { assembly }))
            {
                plugin.Initialize(Context(CancellationToken.None));
                await plugin.TestAsync(CancellationToken.None);
            }
            if (name == "OfficialMcp") await CheckMcpHttp(assembly);
        }
        Console.WriteLine("PASS: official plugins compile against the public SDK and pass simulator self-tests.");
    }

    private static async Task CheckMcpHttp(Assembly assembly)
    {
        var type = assembly.GetType("OfficialMcp+McpServer");
        using (var server = (IDisposable)Activator.CreateInstance(type, new object[] { Context(CancellationToken.None) }))
        using (var lifetime = new CancellationTokenSource())
        {
            // Reserve an ephemeral port only within this test, then hand it to HTTP.sys.
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start(); int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            type.GetMethod("Start").Invoke(server, new object[] { port, lifetime.Token });
            string endpoint = (string)type.GetProperty("Endpoint").GetValue(server, null);
            string access = (string)type.GetProperty("AccessToken").GetValue(server, null);
            var noAuth = await Http(endpoint, null, null, "{}", null, null);
            Assert(noAuth.Item1 == 401, "MCP allowed unauthenticated access.");
            var origin = await Http(endpoint, access, null, "{}", "https://example.invalid", null);
            Assert(origin.Item1 == 403, "MCP allowed a browser Origin.");
            var init = await Http(endpoint, access, null,
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"smoke\",\"version\":\"1\"}}}", null, null);
            Assert(init.Item1 == 200 && init.Item3 != null, "MCP initialization failed.");
            string session = init.Item3;
            object capturedSession = ((System.Collections.IDictionary)type.GetField("sessions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(server))[session];
            Assert((await Http(endpoint, access, session, "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", null, null)).Item1 == 202, "MCP notification status is incorrect.");
            var list = await Http(endpoint, access, session, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}", null, null);
            Assert(list.Item1 == 200 && ((JArray)JObject.Parse(list.Item2)["result"]["tools"]).Count == 30, "MCP HTTP tools discovery failed.");
            var get = await Http(endpoint, access, session, null, null, "GET");
            Assert(get.Item1 == 405, "MCP SSE fallback is incorrect.");
            var large = await Http(endpoint, access, session, new string('x', 65537), null, null);
            Assert(large.Item1 == 413, "MCP allowed an oversized body.");
            Assert((await Http(endpoint, access, session, null, null, "DELETE")).Item1 == 204, "MCP session deletion failed.");
            type.GetProperty("AllowControl").SetValue(server, true, null);
            // Reproduce a request that captured a session just before concurrent DELETE.
            var late = await (Task<JObject>)type.GetMethod("DispatchAsync").Invoke(server, new object[] {
                JObject.Parse("{\"jsonrpc\":\"2.0\",\"id\":99,\"method\":\"tools/call\",\"params\":{\"name\":\"bot_start\"}}"), capturedSession, CancellationToken.None });
            Assert(late["error"] != null && (int)late["error"]["code"] == -32600, "A captured request executed after its MCP session was deleted.");
            Assert((await Http(endpoint, access, session, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}", null, null)).Item1 == 404, "MCP reused a deleted session.");
            type.GetMethod("Stop").Invoke(server, null);
            type.GetMethod("Start").Invoke(server, new object[] { port, lifetime.Token });
            Assert(access != (string)type.GetProperty("AccessToken").GetValue(server, null), "MCP did not rotate its token.");
            Assert((await Http(endpoint, access, null, "{}", null, null)).Item1 == 401, "MCP accepted an old access token.");
            lifetime.Cancel();
            type.GetMethod("Stop").Invoke(server, null);
            Console.WriteLine("PASS: MCP loopback HTTP handshake, authentication, Origin rejection, discovery, limits, sessions, token rotation and shutdown.");
        }
    }

    private static async Task<Tuple<int, string, string>> Http(string endpoint, string access, string session, string body, string origin, string method)
    {
        var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(endpoint);
        request.Proxy = null; request.Method = method ?? "POST"; request.Timeout = 5000;
        request.Accept = "application/json, text/event-stream";
        request.ContentType = "application/json";
        if (access != null) request.Headers["Authorization"] = "Bearer " + access;
        if (session != null) { request.Headers["Mcp-Session-Id"] = session; request.Headers["MCP-Protocol-Version"] = "2025-06-18"; }
        if (origin != null) request.Headers["Origin"] = origin;
        if (body != null)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(body); request.ContentLength = bytes.Length;
            using (var stream = await request.GetRequestStreamAsync()) await stream.WriteAsync(bytes, 0, bytes.Length);
        }
        System.Net.HttpWebResponse response;
        try { response = (System.Net.HttpWebResponse)await request.GetResponseAsync(); }
        catch (System.Net.WebException exception) { response = (System.Net.HttpWebResponse)exception.Response; if (response == null) throw; }
        using (response)
        using (var reader = new StreamReader(response.GetResponseStream()))
            return Tuple.Create((int)response.StatusCode, await reader.ReadToEndAsync(), response.Headers["Mcp-Session-Id"]);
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

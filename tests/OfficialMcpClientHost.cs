using Grimoire.PluginRuntime;
using Grimoire.PluginSdk;
using Grimoire.UI;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// A separate STA process. Runs the exact embedded official plugin with the real
// SDK simulator and native UI host. No Root instance, account, SWF or GBot is run.
internal static class OfficialMcpClientHost
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        try
        {
            using (var lifetime = new CancellationTokenSource())
            using (var root = new Form { ShowInTaskbar = false, Opacity = 0 })
            {
                root.Shown += async (sender, args) =>
                {
                    IPlugin plugin = null;
                    Task run = null;
                    try
                    {
                        Assembly client = typeof(Root).Assembly;
                        Assembly assembly;
                        if (arguments.Length == 1) assembly = Assembly.LoadFrom(Path.GetFullPath(arguments[0]));
                        else
                        {
                            string source = (string)client.GetType("Grimoire.Tools.Plugins.PluginExamples")
                                .GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "OfficialMcp" });
                            var build = PluginCompiler.Compile("OfficialMcpClientTest", source, new[] { typeof(JObject).Assembly.Location });
                            if (!build.Success) throw new Exception("Official plugin compilation failed.");
                            assembly = Assembly.Load(build.Assembly);
                        }
                        plugin = (IPlugin)Activator.CreateInstance(assembly.GetType("OfficialMcp"));
                        var inner = (IPluginContext)Activator.CreateInstance(client.GetType("Grimoire.Tools.Plugins.PluginContext"),
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                            new object[] { null, null, true, "McpClientTest", (Action<string>)(message => { }), lifetime.Token }, null);
                        var nativeUi = (IPluginUiService)Activator.CreateInstance(client.GetType("Grimoire.Tools.Plugins.PluginUiService"),
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                            new object[] { root, false, lifetime.Token }, null);
                        var context = new TestContext(inner, nativeUi);
                        plugin.Initialize(context);
                        run = plugin.RunAsync(lifetime.Token);
                        var window = await context.Ready.Task;
                        await window.UpdateAsync(control =>
                        {
                            // Keep test-owned windows invisible and choose an unused test port.
                            control.FindForm().Opacity = 0;
                            var probe = new TcpListener(IPAddress.Loopback, 0);
                            probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
                            control.Controls.OfType<NumericUpDown>().Single().Value = port;
                            control.Controls.OfType<Button>().Single(b => b.Text == "Start server").PerformClick();
                        }, lifetime.Token);
                        object server = plugin.GetType().GetField("server", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(plugin);
                        Type serverType = server.GetType();
                        // Private stdout pipe to the independent Node client. Never persisted or
                        // echoed by the runner; the bearer token is absent from command arguments.
                        Console.WriteLine(JObject.FromObject(new { ready = true,
                            endpoint = (string)serverType.GetProperty("Endpoint").GetValue(server, null),
                            token = (string)serverType.GetProperty("AccessToken").GetValue(server, null) }).ToString(Newtonsoft.Json.Formatting.None));
                        for (;;)
                        {
                            string line = await Task.Run(() => Console.ReadLine());
                            if (line == null) break;
                            var command = JObject.Parse(line);
                            string action = (string)command["action"];
                            var result = JObject.FromObject(new { id = (int)command["id"], ok = true });
                            if (action == "enable" || action == "disable")
                                await window.UpdateAsync(control => control.Controls.OfType<CheckBox>().Single().Checked = action == "enable", lifetime.Token);
                            else if (action == "state")
                            {
                                var api = inner.GetAutomation();
                                result["speed"] = await api.Options.GetWalkSpeedAsync(lifetime.Token);
                                result["untarget"] = await api.Options.GetAsync(ClientOption.UntargetSelf, lifetime.Token);
                                result["location"] = JObject.FromObject(await api.Maps.GetLocationAsync(lifetime.Token));
                                result["inventory"] = JArray.FromObject(await api.Items.GetInventoryAsync(lifetime.Token));
                                result["bank"] = JArray.FromObject(await api.Bank.GetItemsAsync(lifetime.Token));
                                result["running"] = (await inner.Bot.GetSnapshotAsync()).IsRunning;
                                result["started"] = context.Started;
                                result["cancelled"] = context.Cancelled;
                            }
                            else if (action == "restart")
                            {
                                await window.UpdateAsync(control =>
                                {
                                    control.Controls.OfType<Button>().Single(b => b.Text == "Stop server").PerformClick();
                                    control.Controls.OfType<Button>().Single(b => b.Text == "Start server").PerformClick();
                                }, lifetime.Token);
                                result["token"] = (string)serverType.GetProperty("AccessToken").GetValue(server, null);
                            }
                            else if (action == "close")
                            {
                                await window.CloseAsync();
                                await run;
                            }
                            else if (action == "stop") { Console.WriteLine(result.ToString(Newtonsoft.Json.Formatting.None)); break; }
                            else throw new Exception("Unknown test command.");
                            Console.WriteLine(result.ToString(Newtonsoft.Json.Formatting.None));
                        }
                    }
                    catch (Exception)
                    {
                        // Do not echo credentials or arbitrary exception details through test output.
                        Console.WriteLine("{\"fatal\":true}");
                        Environment.ExitCode = 1;
                    }
                    {
                        lifetime.Cancel();
                        if (run != null) try { await run; } catch (OperationCanceledException) { }
                        if (plugin != null) plugin.Dispose();
                        root.Close();
                    }
                };
                Application.Run(root);
            }
            return Environment.ExitCode;
        }
        catch { Console.Error.WriteLine("MCP test host failed."); return 1; }
    }

    private sealed class TestContext : IPluginContext, IPluginServices, IPluginAutomationServices, IPluginUiService, ICombatService
    {
        private readonly IPluginContext inner;
        private readonly IPluginAutomationServices api;
        private readonly IPluginUiService nativeUi;
        public readonly TaskCompletionSource<IPluginWindow> Ready = new TaskCompletionSource<IPluginWindow>();
        public int Started, Cancelled;
        public TestContext(IPluginContext inner, IPluginUiService nativeUi)
        { this.inner = inner; this.nativeUi = nativeUi; api = inner.GetAutomation(); }
        public string ApiVersion { get { return inner.ApiVersion; } }
        public bool IsTestMode { get { return true; } }
        public Guid? SessionId { get { return null; } }
        public string DataDirectory { get { throw new Exception("Test must not access disk storage."); } }
        public IBotService Bot { get { return inner.Bot; } }
        public void Log(string message) { }
        public Task DelayAsync(int milliseconds, CancellationToken token) { return inner.DelayAsync(milliseconds, token); }
        public CancellationToken LifetimeToken { get { return inner.GetServices().LifetimeToken; } }
        public IGameStateService Game { get { return inner.GetServices().Game; } }
        public IPluginStorage Storage { get { return inner.GetServices().Storage; } }
        public IBotControlService BotControl { get { return api.BotControl; } }
        public IMapService Maps { get { return api.Maps; } }
        public ICombatService Combat { get { return this; } }
        public IItemService Items { get { return api.Items; } }
        public IBankService Bank { get { return api.Bank; } }
        public IClientOptionsService Options { get { return api.Options; } }
        public IPluginUiService Ui { get { return this; } }
        public async Task<IPluginWindow> ShowAsync(string title, Func<Control> factory, CancellationToken token)
        {
            var window = await nativeUi.ShowAsync(title, factory, token);
            Ready.TrySetResult(window);
            return window;
        }
        public Task<CombatSnapshot> GetStateAsync(CancellationToken token) { return api.Combat.GetStateAsync(token); }
        public async Task KillAsync(string monster, int timeoutSeconds, CancellationToken token)
        {
            if (monster != "McpCancellationProbe") { await api.Combat.KillAsync(monster, timeoutSeconds, token); return; }
            // A deterministic test-only long operation, routed through the same
            // public service interface, to verify the real MCP cancellation path.
            Interlocked.Increment(ref Started);
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); throw; }
        }
        public Task UseSkillAsync(int index, CancellationToken token) { return api.Combat.UseSkillAsync(index, token); }
        public Task CancelTargetAsync(CancellationToken token) { return api.Combat.CancelTargetAsync(token); }
        public Task RestAsync(CancellationToken token) { return api.Combat.RestAsync(token); }
    }
}

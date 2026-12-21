using Grimoire.Botting;
using Grimoire.PluginRuntime;
using Grimoire.PluginSdk;
using Grimoire.Tools.Plugins;
using Grimoire.UI;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal static class PluginStudioSmoke
{
    private static int Main(string[] arguments)
    {
        string legacyPath = arguments[0];
        try
        {
            string source = (string)typeof(Root).GetField("DefaultPluginSource", BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();
            PluginBuild built = PluginCompiler.Compile("SmokePlugin", source);
            Assert(built.Success, "The shipped starter did not compile: " + string.Join("; ", built.Diagnostics.Select(item => item.Message)));
            PluginBuild invalid = PluginCompiler.Compile("InvalidPlugin", "public class Broken { not CSharp }");
            Assert(!invalid.Success && invalid.Diagnostics.Any(item => item.Severity == "Error" && item.Line > 0), "Compiler locations are missing.");
            Reject(() => PluginCompiler.ValidateName("../escape"), "Unsafe project name was accepted.");
            Reject(() => PluginCompiler.Compile("Huge", new string('x', PluginCompiler.MaximumSourceCharacters + 1)), "Oversized source was accepted.");
            var clean = PluginCompiler.Check("Clean", source);
            Assert(!clean.Any(item => item.Severity == "Error"), "Live checks reject the SDK starter.");
            var lint = PluginCompiler.Check("Guidance", @"using System.Threading; using System.Threading.Tasks;
public class Guidance { public async void Work() { Thread.Sleep(1); await Task.Delay(1); }
public int Block() { return Task.FromResult(1).Result; } }");
            Assert(lint.Any(item => item.Id == "GP001") && lint.Count(item => item.Id == "GP002") == 2, "Plugin guidance is missing.");
            var syntax = PluginCompiler.Check("Syntax", "public class Broken { not CSharp }");
            Assert(syntax.Any(item => item.Severity == "Error" && item.Column > 0), "Live compiler errors are missing locations.");
            var noExecution = PluginCompiler.Check("NoExecution", "public class NoExecution { static NoExecution() { throw new System.Exception(\"Must never run during checks\"); } }");
            Assert(!noExecution.Any(item => item.Severity == "Error"), "Code checking unexpectedly executes static constructors.");
            using (var cancelledCheck = new CancellationTokenSource())
            {
                cancelledCheck.Cancel(); bool cancelled = false;
                try { PluginCompiler.Check("Cancelled", source, null, cancelledCheck.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                Assert(cancelled, "Code checks ignore cancellation.");
            }

            Assembly assembly = Assembly.Load(built.Assembly);
            IPlugin plugin = (IPlugin)Activator.CreateInstance(assembly.GetTypes().Single(type => typeof(IPlugin).IsAssignableFrom(type)));
            var context = new FakeContext();
            plugin.Initialize(context);
            plugin.TestAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert(context.Starts == 1 && context.Stops == 1 && !context.Running, "The starter's self-test did not exercise the simulated bot.");
            Type contextType = typeof(Root).Assembly.GetType("Grimoire.Tools.Plugins.PluginContext");
            var hostedContext = (IPluginContext)Activator.CreateInstance(contextType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { null, null, true, "Smoke", (Action<string>)(message => { }), CancellationToken.None }, null);
            plugin.Initialize(hostedContext);
            plugin.TestAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert(!(hostedContext.Bot.GetSnapshotAsync().Result.IsRunning), "The host's test bot was left running.");
            plugin.Initialize(context);
            using (var cancellation = new CancellationTokenSource(50))
            {
                bool cancelled = false;
                try { plugin.RunAsync(cancellation.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { cancelled = true; }
                Assert(cancelled, "The starter did not observe cooperative cancellation.");
            }
            plugin.Dispose();

            const string legacy = @"using System.Threading.Tasks;
using Grimoire.Tools.Plugins;
using Grimoire.Botting;
[GrimoirePluginEntry]
internal class Legacy : IGrimoirePlugin {
 public Legacy() { }
 public string Author { get { return ""Smoke""; } }
 public string Description { get { return ""Compatibility""; } }
 public void Load() { }
 public void Unload() { }
}
public class CustomCommand : IBotCommand { public Task Execute(IBotEngine engine) { return Task.CompletedTask; } }";
            var legacyBuild = PluginCompiler.Compile("LegacySmoke", legacy, new[] { typeof(Root).Assembly.Location });
            Assert(legacyBuild.Success, "The legacy plugin API no longer compiles.");
            File.WriteAllBytes(legacyPath, legacyBuild.Assembly);
            var loader = new GrimoirePlugin(legacyPath);
            Assert(loader.Load(), "Legacy plugin loader failed: " + loader.LastError);
            Assert(!new GrimoirePlugin(legacyPath).Load(), "Duplicate plugin loading was accepted.");
            Assert(loader.Unload(), "Legacy plugin cleanup failed.");
            var command = (IBotCommand)Activator.CreateInstance(Assembly.Load(legacyBuild.Assembly).GetType("CustomCommand"));
            bool disallowed = false;
            try { JsonConvert.SerializeObject(command, BotJson.CreateSettings()); }
            catch (JsonSerializationException) { disallowed = true; }
            Assert(disallowed, "External command types must remain excluded from legacy GBots.");

            MethodInfo validate = typeof(Root).GetMethod("ValidateModernPreferences", BindingFlags.Static | BindingFlags.NonPublic);
            validate.Invoke(null, new object[] { new AppPreferenceSnapshot { ActiveClientFramesPerSecond = 60, InactiveClientFramesPerSecond = 15 } });
            bool rejected = false;
            try { validate.Invoke(null, new object[] { new AppPreferenceSnapshot { ActiveClientFramesPerSecond = 999, InactiveClientFramesPerSecond = 15 } }); }
            catch (TargetInvocationException exception) { rejected = exception.InnerException is ArgumentException; }
            Assert(rejected, "Modern settings accepted invalid FPS.");
            var protocol = typeof(Root).Assembly.GetType("Grimoire.UI.Modern.ModernUiProtocol");
            var parse = protocol.GetMethod("TryParseRequest");
            var envelope = new JObject();
            envelope["protocol"] = "1.0"; envelope["id"] = "smoke";
            envelope["method"] = "plugins.run"; envelope["params"] = new JObject();
            object[] args = { envelope.ToString(), null, null };
            Assert(!(bool)parse.Invoke(null, args), "Run accepted a missing session identity.");
            Console.WriteLine("PASS: starter compilation, diagnostics, source bounds, SDK self-test, cancellation, legacy DLL loading, GBot type isolation and settings validation.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
        // The process retains Assembly.LoadFile DLLs. The PowerShell runner cleans
        // this unique fixture after this process has exited and released the file.
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    { try { action(); } catch (ArgumentException) { return; } throw new Exception(message); }

    private sealed class FakeContext : IPluginContext, IBotService
    {
        public int Starts, Stops;
        public bool Running;
        public string ApiVersion { get { return "1.0"; } }
        public bool IsTestMode { get { return true; } }
        public Guid? SessionId { get { return null; } }
        public string DataDirectory { get { throw new Exception("The starter should not use disk storage."); } }
        public IBotService Bot { get { return this; } }
        public void Log(string message) { }
        public Task DelayAsync(int milliseconds, CancellationToken token) { return Task.Delay(milliseconds, token); }
        public Task<BotSnapshot> GetSnapshotAsync() { return Task.FromResult(new BotSnapshot { Name = "Fake", IsRunning = Running, CommandCount = 3 }); }
        public Task LoadAsync(string path) { return Task.CompletedTask; }
        public Task StartAsync() { Starts++; Running = true; return Task.CompletedTask; }
        public Task StopAsync() { Stops++; Running = false; return Task.CompletedTask; }
        public Task PauseAsync() { Running = false; return Task.CompletedTask; }
        public Task ResumeAsync() { Running = true; return Task.CompletedTask; }
    }
}

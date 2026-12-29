using Grimoire.Botting;
using Grimoire.Clients;
using Grimoire.PluginRuntime;
using Grimoire.PluginSdk;
using Grimoire.UI;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Tools.Plugins
{
    // The editor accepts only bounded source and opaque build IDs. It does not expose a
    // general filesystem/process bridge. User code runs with the existing plugin trust model.
    internal sealed class PluginStudio : IDisposable
    {
        private readonly Root root;
        private readonly Dictionary<string, BuildJob> builds = new Dictionary<string, BuildJob>();
        private readonly object gate = new object();
        private RunJob run;
        private int loadedRuns;
        private bool disposed;
        private CancellationTokenSource checkCancellation;
        private readonly SemaphoreSlim checkGate = new SemaphoreSlim(1, 1);

        private static string[] CompilerReferences() => new[]
        {
            typeof(Root).Assembly.Location, typeof(DarkUI.Forms.DarkForm).Assembly.Location,
            typeof(JsonConvert).Assembly.Location, typeof(AxShockwaveFlashObjects.AxShockwaveFlash).Assembly.Location,
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Interop.ShockwaveFlashObjects.dll")
        };

        public Task<CompilerMessage[]> CheckAsync(string name, string source)
        {
            PluginCompiler.ValidateName(name);
            if (string.IsNullOrWhiteSpace(source) || source.Length > PluginCompiler.MaximumSourceCharacters)
                throw new ArgumentException("Enter up to 48,000 characters of C# source.");
            var cancellation = new CancellationTokenSource();
            lock (gate)
            {
                if (disposed) { cancellation.Dispose(); throw new ObjectDisposedException(nameof(PluginStudio)); }
                checkCancellation?.Cancel();
                checkCancellation = cancellation;
            }
            return Task.Run(async () =>
            {
                try
                {
                    await checkGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
                    try { return PluginCompiler.Check(name, source, CompilerReferences(), cancellation.Token); }
                    finally { checkGate.Release(); }
                }
                finally
                {
                    lock (gate)
                    {
                        if (ReferenceEquals(checkCancellation, cancellation)) checkCancellation = null;
                        cancellation.Dispose();
                    }
                }
            });
        }

        private sealed class BuildJob
        {
            public string Id = Guid.NewGuid().ToString("N");
            public string Name;
            public PluginBuild Build;
            public string Error;
            public bool Complete;
        }
        private sealed class RunJob
        {
            public string Id = Guid.NewGuid().ToString("N");
            public CancellationTokenSource Cancellation;
            public string State = "Running";
            public readonly Queue<string> Output = new Queue<string>();
            public IPlugin Plugin;
        }

        public PluginStudio(Root root) { this.root = root; }

        public JObject Build(string name, string source)
        {
            PluginCompiler.ValidateName(name);
            if (string.IsNullOrWhiteSpace(source) || source.Length > PluginCompiler.MaximumSourceCharacters)
                throw new ArgumentException("Enter up to 48,000 characters of C# source.");
            var job = new BuildJob { Name = name };
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(PluginStudio));
                if (builds.Values.Any(item => !item.Complete)) throw new InvalidOperationException("A compilation is already in progress.");
                // Build bytes are bounded by the number retained, not by the editor's lifetime.
                if (builds.Count >= 8) builds.Remove(builds.Keys.First());
                builds.Add(job.Id, job);
            }
            Task.Run(() =>
            {
                PluginBuild result = null;
                string error = null;
                try
                {
                    result = PluginCompiler.Compile(name, source, CompilerReferences());
                }
                catch (Exception exception) { error = exception.Message; }
                lock (gate) { job.Build = result; job.Error = error; job.Complete = true; }
            });
            return new JObject { ["buildId"] = job.Id };
        }

        public JObject BuildStatus(string id)
        {
            lock (gate)
            {
                BuildJob job = RequireBuild(id);
                return new JObject
                {
                    ["complete"] = job.Complete, ["success"] = job.Build?.Success ?? false,
                    ["error"] = job.Error,
                    ["diagnostics"] = JArray.FromObject(job.Build?.Diagnostics ?? new CompilerMessage[0])
                };
            }
        }

        public byte[] GetAssembly(string id, out string name)
        {
            lock (gate)
            {
                BuildJob job = RequireBuild(id);
                if (!job.Complete || job.Build == null || !job.Build.Success)
                    throw new InvalidOperationException("Compile successfully before exporting or running.");
                name = job.Name;
                return job.Build.Assembly;
            }
        }

        private BuildJob RequireBuild(string id)
        {
            if (id == null || !builds.TryGetValue(id, out BuildJob job))
                throw new ArgumentException("This build has expired. Compile again.");
            return job;
        }

        public JObject Start(string buildId, ClientSession session, bool test)
        {
            string name;
            byte[] bytes = GetAssembly(buildId, out name);
            RunJob job;
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(PluginStudio));
                if (run != null && (run.State == "Running" || run.State == "Stopping"))
                    throw new InvalidOperationException("Stop the current plugin and wait for it to finish first.");
                if (loadedRuns >= 30)
                    throw new InvalidOperationException("Restart Grimoire before loading more editor runs. .NET Framework retains loaded assemblies.");
                if (!test && (session == null || session.IsDisposed))
                    throw new InvalidOperationException("Select a live client for Run, or use Test without a game.");
                loadedRuns++;
                job = new RunJob
                {
                    Cancellation = test ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(session.LifetimeToken)
                };
                run = job;
            }
            if (test) job.Cancellation.CancelAfter(TimeSpan.FromSeconds(30));
            var context = new PluginContext(root, test ? null : session, test, name, text => Append(job, text), job.Cancellation.Token);
            Task.Run(async () =>
            {
                string finalState = "Completed";
                try
                {
                    job.Plugin = CreatePlugin(Assembly.Load(bytes));
                    job.Plugin.Initialize(context);
                    Append(job, test ? "Self-test started with a simulated bot. This is not a security sandbox." : "Plugin started for the captured client.");
                    if (test) await job.Plugin.TestAsync(job.Cancellation.Token);
                    else await job.Plugin.RunAsync(job.Cancellation.Token);
                    job.Cancellation.Token.ThrowIfCancellationRequested();
                    Append(job, test ? "Self-test passed." : "Run completed.");
                }
                catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
                { finalState = "Stopped"; Append(job, "Cancellation completed."); }
                catch (Exception exception)
                { finalState = "Failed"; Append(job, exception.GetBaseException().Message); }
                finally
                {
                    try { job.Cancellation.Cancel(); }
                    catch (Exception exception) { finalState = "Failed"; Append(job, "Cancellation cleanup failed: " + exception.Message); }
                    try { job.Plugin?.Dispose(); }
                    catch (Exception exception) { finalState = "Failed"; Append(job, "Cleanup failed: " + exception.Message); }
                    lock (gate) { job.State = finalState; job.Plugin = null; job.Cancellation.Dispose(); }
                }
            });
            return new JObject { ["runId"] = job.Id };
        }

        internal static IPlugin CreatePlugin(Assembly assembly)
        {
            Type[] entries = assembly.GetTypes().Where(type => type.IsDefined(typeof(PluginEntryAttribute), false)).ToArray();
            if (entries.Length != 1 || !entries[0].IsPublic || entries[0].IsAbstract
                || !typeof(IPlugin).IsAssignableFrom(entries[0]) || entries[0].GetConstructor(Type.EmptyTypes) == null)
                throw new InvalidOperationException("Provide exactly one public, non-abstract [PluginEntry] class implementing IPlugin, with a public parameterless constructor.");
            return (IPlugin)Activator.CreateInstance(entries[0]);
        }

        private void Append(RunJob job, string text)
        {
            text = text ?? string.Empty;
            if (text.Length > 2000) text = text.Substring(0, 2000);
            lock (gate)
            {
                if (job.Output.Count >= 100) job.Output.Dequeue();
                job.Output.Enqueue(text);
            }
        }

        public JObject Status()
        {
            lock (gate) return new JObject
            {
                ["runId"] = run?.Id, ["state"] = run?.State ?? "Idle",
                ["output"] = run == null ? new JArray() : new JArray(run.Output)
            };
        }

        public void Stop()
        {
            lock (gate)
            {
                if (run == null || (run.State != "Running" && run.State != "Stopping")) return;
                run.State = "Stopping";
                run.Cancellation.Cancel();
            }
        }

        public void Dispose() { lock (gate) { disposed = true; checkCancellation?.Cancel(); Stop(); builds.Clear(); } }
    }

    internal sealed partial class PluginContext : IPluginContext, IBotService, IPluginServices, IGameStateService
    {
        private readonly Control root;
        private readonly ClientSession session;
        private readonly Action<string> logger;
        private readonly CancellationToken lifetime;
        private readonly PluginSdk.BotSnapshot simulated = new PluginSdk.BotSnapshot { Name = "Simulated bot", CommandCount = 3 };
        private readonly object simulationGate = new object();
        public string ApiVersion => "1.2";
        public bool IsTestMode { get; }
        public Guid? SessionId => session?.Id;
        public string DataDirectory { get; }
        public IBotService Bot => this;
        public CancellationToken LifetimeToken => lifetime;
        public IGameStateService Game => this;
        public IPluginStorage Storage { get; }

        public PluginContext(Control root, ClientSession session, bool test, string name, Action<string> logger, CancellationToken lifetime)
        {
            this.root = root; this.session = session; this.logger = logger; this.lifetime = lifetime; IsTestMode = test;
            DataDirectory = Path.Combine(AppPaths.DataDirectory, test ? "PluginTests" : "PluginData", PluginCompiler.ValidateName(name));
            Storage = new PluginStorage(DataDirectory, test, lifetime);
            Ui = new PluginUiService(root, test, lifetime);
        }
        public void Log(string message) { logger(message); }
        public async Task DelayAsync(int milliseconds, CancellationToken cancellationToken)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, cancellationToken))
                await Task.Delay(milliseconds, linked.Token).ConfigureAwait(false);
        }

        private async Task<T> OnUi<T>(Func<T> action, CancellationToken cancellationToken = default(CancellationToken), bool cleanup = false)
        {
            var ownerToken = cleanup ? session.LifetimeToken : lifetime;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ownerToken, cancellationToken))
            {
                linked.Token.ThrowIfCancellationRequested();
                var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (linked.Token.Register(() => completion.TrySetCanceled()))
                {
                    Action invoke = () =>
                    {
                        try
                        {
                            // A queued action can outlive cancellation and disposal of the linked source.
                            if (completion.Task.IsCompleted) return;
                            ownerToken.ThrowIfCancellationRequested();
                            cancellationToken.ThrowIfCancellationRequested();
                            if (session == null || session.IsDisposed) throw new InvalidOperationException("The plugin's client was closed.");
                            using (ClientSessionContext.Push(session)) completion.TrySetResult(action());
                        }
                        catch (Exception exception) { completion.TrySetException(exception); }
                    };
                    if (root == null || root.IsDisposed || !root.IsHandleCreated) throw new InvalidOperationException("The application UI is unavailable.");
                    if (root.InvokeRequired) root.BeginInvoke(invoke); else invoke();
                    return await completion.Task.ConfigureAwait(false);
                }
            }
        }

        Task<GameSnapshot> IGameStateService.GetSnapshotAsync(CancellationToken cancellationToken)
        {
            lifetime.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            if (IsTestMode) return Task.FromResult(new GameSnapshot
            { ObservedAtUtc = DateTimeOffset.UtcNow, IsReady = true, IsLoggedIn = true, Engine = "Simulated" });
            return OnUi(() => new GameSnapshot
            {
                SessionId = session.Id, ObservedAtUtc = DateTimeOffset.UtcNow,
                IsReady = session.IsReady, IsLoggedIn = session.GameState.IsLoggedIn,
                Engine = session.FlashBridge.Engine.ToString(), PingMilliseconds = session.LatestPingLatency,
                MapId = session.GameState.MapId
            }, cancellationToken);
        }

        public Task<PluginSdk.BotSnapshot> GetSnapshotAsync()
        {
            lifetime.ThrowIfCancellationRequested();
            if (IsTestMode) lock (simulationGate) return Task.FromResult(new PluginSdk.BotSnapshot
            { Name = simulated.Name, IsRunning = simulated.IsRunning, CommandCount = simulated.CommandCount,
                CommandIndex = simulated.CommandIndex, IsReady = true, IsLoggedIn = true, ObservedAtUtc = DateTimeOffset.UtcNow });
            return OnUi(() => new PluginSdk.BotSnapshot
            {
                SessionId = session.Id, Name = session.BotDocument.DisplayName,
                ObservedAtUtc = DateTimeOffset.UtcNow, IsReady = session.IsReady,
                CommandIndex = session.BotEngine.Index, CommandCount = session.BotDocument.Configuration.Commands.Count,
                IsRunning = session.BotEngine.IsRunning, IsLoggedIn = session.GameState.IsLoggedIn
            });
        }

        public Task LoadAsync(string path)
        {
            lifetime.ThrowIfCancellationRequested();
            if (IsTestMode) { lock (simulationGate) simulated.Name = Path.GetFileName(path); return Task.CompletedTask; }
            return OnUi(() =>
            {
                if (session.BotEngine.IsRunning) throw new InvalidOperationException("Stop the bot before replacing its document.");
                if (!File.Exists(path) || new FileInfo(path).Length > 32L * 1024 * 1024)
                    throw new InvalidDataException("Choose an existing GBot smaller than 32 MB.");
                var config = JsonConvert.DeserializeObject<Configuration>(File.ReadAllText(path), BotJson.CreateSettings());
                if (config?.Commands == null || config.Commands.Any(command => command == null)
                    || config.Skills == null || config.Quests == null || config.Boosts == null
                    || config.Drops == null || config.Items == null || config.NotifyUponDrop == null)
                    throw new InvalidDataException("The bot document is invalid.");
                session.BotDocument.Replace(config, path);
                session.BotEngine.Configuration = config;
                return true;
            });
        }
        private Task Change(string action, CancellationToken cancellationToken = default(CancellationToken))
        {
            lifetime.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            if (IsTestMode) { lock (simulationGate) simulated.IsRunning = action == "start" || action == "resume"; return Task.CompletedTask; }
            return OnUi(() =>
            {
                var engine = session.BotEngine;
                switch (action)
                {
                    case "start":
                        if (!session.IsReady || !session.GameState.IsLoggedIn) throw new InvalidOperationException("Log into the selected client before starting its bot.");
                        if (engine.IsRunning) throw new InvalidOperationException("The bot is already running.");
                        if (session.BotDocument.Configuration.Commands.Count == 0) throw new InvalidOperationException("Load a GBot with commands first.");
                        engine.Start(session.BotDocument.Configuration); break;
                    case "stop": engine.Stop(); break;
                    case "pause": engine.Pause(); break;
                    case "resume":
                        if (!session.IsReady || !session.GameState.IsLoggedIn) throw new InvalidOperationException("Log into the selected client before resuming its bot.");
                        engine.Resume(session.BotDocument.Configuration); break;
                }
                return true;
            }, cancellationToken);
        }
        public Task StartAsync() => Change("start");
        public Task StopAsync() => Change("stop");
        public Task PauseAsync() => Change("pause");
        public Task ResumeAsync() => Change("resume");
    }
}

using DarkUI.Forms;
using Grimoire.Clients;
using Grimoire.PluginRuntime;
using Grimoire.Tools;
using Grimoire.Tools.Plugins;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private PluginStudio pluginStudio;
        private readonly Dictionary<string, Task<JToken>> workbenchOperations = new Dictionary<string, Task<JToken>>();
        private IList<UpdateRelease> settingsReleases = new List<UpdateRelease>();
        private bool studioHotkeysSuppressed;
        private string modernWorkspace;
        private PluginStudio Studio => pluginStudio ?? (pluginStudio = new PluginStudio(this));
        private PluginCatalog pluginCatalog;
        private PluginCatalog PluginCatalog => pluginCatalog ?? (pluginCatalog = new PluginCatalog(AppDomain.CurrentDomain.BaseDirectory));

        private JToken InvokeWorkbench(string method, JObject parameters)
        {
            switch (method)
            {
                case "home.content.releases":
                    return BeginWorkbenchOperation(async () => await HomeContentService.GetReleasesAsync(CancellationToken.None));
                case "home.content.calendar":
                    return BeginWorkbenchOperation(async () => await HomeContentService.GetCalendarAsync(CancellationToken.None));
                case "home.content.open":
                    string sourceUrl = parameters.Value<string>("url");
                    if (!HomeContentService.IsSourceUrl(sourceUrl)) throw new ArgumentException("Choose an official release or calendar link.");
                    Process.Start(new ProcessStartInfo(sourceUrl) { UseShellExecute = true });
                    return Accepted();
                case "plugins.check":
                    return BeginWorkbenchOperation(async () => new JObject { ["diagnostics"] = JArray.FromObject(await Studio.CheckAsync(parameters.Value<string>("name"), parameters.Value<string>("source"))) });
                case "plugins.manager.state": return PluginCatalog.GetState();
                case "plugins.manager.load":
                    return PluginCatalog.Load(parameters.Value<string>("pluginId"), parameters.Value<string>("sessionId") == null
                        ? null : RequireModernSession(parameters));
                case "plugins.manager.unload": return PluginCatalog.Unload(parameters.Value<string>("pluginId"));
                case "plugins.manager.browse":
                    using (var picker = new OpenFileDialog { Title = "Choose a trusted Grimoire plugin", Filter = "Grimoire plugin DLL|*.dll", CheckFileExists = true })
                    {
                        if (picker.ShowDialog(this) != DialogResult.OK) return new JObject { ["cancelled"] = true };
                        PluginCatalog.AddPickedFile(picker.FileName);
                        return PluginCatalog.GetState();
                    }
                case "workspace.open":
                    string workspace = parameters.Value<string>("workspace");
                    if (workspace != "plugins" && workspace != "settings" && workspace != "repository" && workspace != "legionnaire" && workspace != "accounts" && workspace != "bot-manager-v2" && workspace != "plugin-manager") throw new ArgumentException("Unknown workspace.");
                    modernWorkspace = workspace;
                    // Hide native/windowed game surfaces without disposing or disconnecting them.
                    ShowHome();
                    return Accepted();
                case "workspace.focus":
                    studioHotkeysSuppressed = parameters.Value<bool?>("editing") == true;
                    KeyboardHook.Instance.SuppressHotkeyEvents = studioHotkeysSuppressed;
                    return Accepted();
                case "plugins.project":
                    string example = parameters.Value<string>("example");
                    if (example != null)
                    {
                        if (example != "BotRunMonitor") throw new ArgumentException("Choose an editor sample. Official plugins are available in Plugin Manager.");
                        return new JObject { ["name"] = example, ["source"] = PluginExamples.Read(example) };
                    }
                    return ReadPluginProject(parameters.Value<string>("name") ?? "MyPlugin");
                case "plugins.save":
                    string name = PluginCompiler.ValidateName(parameters.Value<string>("name"));
                    string source = parameters.Value<string>("source");
                    ValidatePluginSource(source);
                    AtomicFile.WriteAllLines(PluginProjectPath(name), new[] { source });
                    return new JObject { ["saved"] = true };
                case "plugins.import":
                    using (var picker = new OpenFileDialog { Filter = "C# source|*.cs", CheckFileExists = true })
                    {
                        if (picker.ShowDialog(this) != DialogResult.OK) return new JObject { ["cancelled"] = true };
                        if (new FileInfo(picker.FileName).Length > 192000) throw new InvalidOperationException("Source files must be smaller than 192 KB.");
                        string imported = File.ReadAllText(picker.FileName);
                        ValidatePluginSource(imported);
                        return new JObject { ["name"] = "ImportedPlugin", ["source"] = imported };
                    }
                case "plugins.compile":
                    return Studio.Build(parameters.Value<string>("name"), parameters.Value<string>("source"));
                case "plugins.buildStatus": return Studio.BuildStatus(parameters.Value<string>("buildId"));
                case "plugins.run": return Studio.Start(parameters.Value<string>("buildId"), RequireModernSession(parameters), false);
                case "plugins.test": return Studio.Start(parameters.Value<string>("buildId"), null, true);
                case "plugins.status": return Studio.Status();
                case "plugins.stop": Studio.Stop(); return Accepted();
                case "plugins.export":
                    string exportedName;
                    byte[] bytes = Studio.GetAssembly(parameters.Value<string>("buildId"), out exportedName);
                    return ExportPluginFile(exportedName + ".dll", bytes);
                case "plugins.exportSdk":
                    return ExportPluginFile("Grimoire.PluginSdk.dll", File.ReadAllBytes(typeof(Grimoire.PluginSdk.IPlugin).Assembly.Location));
                case "settings.load": return BuildSettingsState();
                case "settings.onboarding.load":
                    return new JObject { ["preferences"] = JObject.FromObject(AppPreferences.LoadForOnboarding()), ["nativeRuffleAvailable"] = GameRuntimeManager.NativeRuffleAvailable };
                case "settings.onboarding.complete": return CompleteOnboarding(parameters);
                case "settings.onboarding.reset":
                    AppPreferences.ResetOnboarding();
                    modernWorkspace = null;
                    ShowHome();
                    RequestModernUiStateRefresh();
                    return Accepted();
                case "settings.onboarding.restart":
                case "settings.restart":
                    if (AppPreferences.IsOnboardingRequired)
                        throw new InvalidOperationException("Complete setup before restarting.");
                    if (!RestartForSavedPreferences())
                        return new JObject { ["cancelled"] = true };
                    return Accepted();
                case "settings.save": return SaveModernSettings(parameters);
                case "settings.logs":
                    string debugSnapshot = LogForm.Instance.GetDebugLogSnapshot(64000);
                    return BeginWorkbenchOperation(async () => new JObject
                    { ["report"] = await Task.Run(() => SupportDiagnostics.BuildReport(debugSnapshot)) });
                case "settings.releases":
                    bool prerelease = AppPreferences.Load().UsePrereleaseUpdates;
                    return BeginWorkbenchOperation(async () =>
                    {
                        settingsReleases = await UpdateService.GetAvailableReleasesAsync(prerelease, CancellationToken.None);
                        return new JObject { ["releases"] = new JArray(settingsReleases.Select(release => new JObject
                        {
                            ["tag"] = release.TagName, ["version"] = release.Version.ToString(3),
                            ["prerelease"] = release.IsPrerelease, ["refresh"] = release.IsRefresh, ["current"] = UpdateService.IsInstalledRelease(release),
                            ["canInstall"] = !UpdateService.IsInstalledRelease(release)
                                && (release.Version >= UpdateService.CurrentVersion || release.PortableAsset != null)
                        })) };
                    });
                case "settings.install":
                    UpdateRelease selected = settingsReleases.FirstOrDefault(release => release.TagName == parameters.Value<string>("tag"));
                    if (selected == null) throw new InvalidOperationException("Refresh official releases and choose a version.");
                    return BeginWorkbenchOperation(async () => new JObject
                    { ["installed"] = await InstallApplicationReleaseAsync(selected, null) });
                case "settings.checkUpdate":
                    return BeginWorkbenchOperation(async () => new JObject
                    { ["version"] = (await CheckForApplicationUpdateAsync(false))?.Version.ToString(3) ?? "" });
                case "settings.openDiagnostics":
                    Process.Start(new ProcessStartInfo(AppPaths.DataDirectory) { UseShellExecute = true });
                    return Accepted();
                case "settings.deleteCredentials":
                    if (!ConfirmWorkbench("Delete character information?", "Permanently delete all saved accounts and encrypted passwords? This cannot be undone."))
                        return new JObject { ["cancelled"] = true };
                    AccountVault.DeleteAllAccounts(); RefreshHomeAccounts(); return Accepted();
                case "settings.reset":
                    if (!ConfirmWorkbench("Full reset Grimoire?", "Remove settings, saved accounts, logs, recovery data, cache and updates? Bot folders and saved plugin source projects are preserved. Grimoire will restart. This cannot be undone."))
                        return new JObject { ["cancelled"] = true };
                    // Retain the existing close/update safeguard before touching running clients.
                    if (!CanCloseForWorkbenchReset()) return new JObject { ["cancelled"] = true };
                    AccountVault.DeleteAllAccounts(); AppDataReset.ResetAll();
                    StartupDiagnostics.PrepareForFullReset(); RestartAfterFullReset(); return Accepted();
                case "workspace.operation":
                    string id = parameters.Value<string>("operationId");
                    if (id == null || !workbenchOperations.TryGetValue(id, out Task<JToken> task))
                        throw new ArgumentException("The operation has expired.");
                    if (!task.IsCompleted) return new JObject { ["complete"] = false };
                    if (task.IsFaulted) throw new InvalidOperationException(task.Exception.GetBaseException().Message);
                    if (task.IsCanceled) throw new InvalidOperationException("The operation was cancelled.");
                    return new JObject { ["complete"] = true, ["result"] = task.Result };
                default: throw new ArgumentException("Unknown workspace action.");
            }
        }

        private bool CanCloseForWorkbenchReset()
        {
            return !ClientSessions.Sessions.Any(session => session.BotEngine?.IsRunning == true || session.GameState.IsLoggedIn)
                || ConfirmWorkbench("Close active clients?", "Reset will close the active clients and bots. Continue?");
        }

        private JObject CompleteOnboarding(JObject parameters)
        {
            if (!AppPreferences.IsOnboardingRequired)
                throw new InvalidOperationException("Use Redo onboarding in Settings to start setup again.");
            foreach (string field in new[] { "interfaceMode", "gameEngine", "renderingProfile" })
                if (parameters[field]?.Type != JTokenType.Integer)
                    throw new ArgumentException("Choose an interface, engine and rendering profile.");
            foreach (string field in new[] { "enableMultiClient", "usePrereleaseUpdates" })
                if (parameters[field]?.Type != JTokenType.Boolean)
                    throw new ArgumentException("Choose whether to enable each experimental option.");

            // Merge only onboarding choices into the latest settings; retain all other preferences.
            AppPreferenceSnapshot preferences = AppPreferences.Load();
            preferences.InterfaceMode = (UserInterfaceMode)parameters.Value<int>("interfaceMode");
            preferences.GameEngine = (GameEngineKind)parameters.Value<int>("gameEngine");
            preferences.RenderingProfile = (FlashRenderingProfile)parameters.Value<int>("renderingProfile");
            preferences.EnableMultiClient = parameters.Value<bool>("enableMultiClient");
            preferences.UsePrereleaseUpdates = parameters.Value<bool>("usePrereleaseUpdates");
            if (!preferences.EnableMultiClient)
            {
                if (OpenClientCount > 1)
                    throw new InvalidOperationException("Close additional clients before disabling multi-client mode.");
                preferences.AllowUnlimitedClients = false;
            }
            ValidateModernPreferences(preferences);
            GameRuntimeManager.ValidateSelection(preferences.GameEngine);
            AppPreferences.Save(preferences, completeOnboarding: true);
            ApplyPreferences();
            if (startupComplete && primarySession == null)
            {
                var failures = new List<string>();
                InitializeStartupClient(failures);
            }
            RequestModernUiStateRefresh();
            return new JObject { ["saved"] = true, ["restartRequired"] = preferences.InterfaceMode == UserInterfaceMode.Legacy || preferences.GameEngine != GameRuntimeManager.SelectedEngine };
        }

        private JObject BeginWorkbenchOperation(Func<Task<JToken>> action)
        {
            if (workbenchOperations.Count >= 16)
            {
                string completed = workbenchOperations.FirstOrDefault(pair => pair.Value.IsCompleted).Key;
                if (completed == null) throw new InvalidOperationException("Too many operations are in progress.");
                workbenchOperations.Remove(completed);
            }
            string id = Guid.NewGuid().ToString("N");
            workbenchOperations.Add(id, action());
            return new JObject { ["operationId"] = id };
        }

        private static void ValidatePluginSource(string source)
        {
            if (string.IsNullOrWhiteSpace(source) || source.Length > PluginCompiler.MaximumSourceCharacters)
                throw new ArgumentException("Enter between 1 and 48,000 characters of C# source.");
        }

        private static string PluginProjectPath(string name)
        {
            return Path.Combine(AppPaths.DataDirectory, "PluginProjects", PluginCompiler.ValidateName(name) + ".cs");
        }

        private JObject ReadPluginProject(string name)
        {
            string path = PluginProjectPath(name);
            string projectSource = File.Exists(path) && new FileInfo(path).Length <= 192000 ? File.ReadAllText(path) : DefaultPluginSource;
            ValidatePluginSource(projectSource);
            return new JObject { ["name"] = name, ["source"] = projectSource };
        }

        private JObject ExportPluginFile(string name, byte[] bytes)
        {
            using (var picker = new SaveFileDialog { FileName = name, Filter = ".NET library|*.dll", DefaultExt = "dll", OverwritePrompt = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return new JObject { ["cancelled"] = true };
                // The destination is selected by the native picker, never supplied by webpage JSON.
                File.WriteAllBytes(picker.FileName, bytes);
                return new JObject { ["exported"] = true };
            }
        }

        private JObject BuildSettingsState()
        {
            return new JObject
            {
                ["preferences"] = JObject.FromObject(AppPreferences.Load()),
                ["currentVersion"] = UpdateService.CurrentDisplayVersion,
                ["nativeRuffleAvailable"] = GameRuntimeManager.NativeRuffleAvailable,
                ["gameEngineAtStartup"] = (int)GameRuntimeManager.SelectedEngine,
                ["bindings"] = new JArray(Hotkeys.SettingsBindingDefinitions.Select(definition =>
                {
                    HotkeyGesture? binding = Hotkeys.GetBindingGesture(definition.ActionIndex);
                    return new JObject
                    {
                        ["action"] = definition.ActionIndex, ["label"] = definition.DisplayName,
                        ["key"] = (int)(binding?.Key ?? Keys.None), ["modifiers"] = (int)(binding?.Modifiers ?? Keys.None),
                        ["display"] = binding?.ToString() ?? "None", ["defaultKey"] = (int)definition.DefaultKey
                    };
                }))
            };
        }

        internal static void ValidateModernPreferences(AppPreferenceSnapshot value)
        {
            if (value == null || !Enum.IsDefined(typeof(UserInterfaceMode), value.InterfaceMode)
                || !Enum.IsDefined(typeof(GameEngineKind), value.GameEngine)
                || !Enum.IsDefined(typeof(FlashRenderingProfile), value.RenderingProfile)
                || !Enum.IsDefined(typeof(FlashRenderQuality), value.RenderQuality)
                || !Enum.IsDefined(typeof(RuffleRendererPreference), value.RuffleRenderer)
                || !Enum.IsDefined(typeof(RuffleQualityPreference), value.RuffleQuality)
                || value.ActiveClientFramesPerSecond < 1 || value.ActiveClientFramesPerSecond > 240
                || value.InactiveClientFramesPerSecond < 1 || value.InactiveClientFramesPerSecond > 60
                || (value.AllowUnlimitedClients && !value.EnableMultiClient))
                throw new ArgumentException("The settings contain an invalid choice or frame-rate range.");
        }

        private JObject SaveModernSettings(JObject parameters)
        {
            var preferences = parameters["preferences"]?.ToObject<AppPreferenceSnapshot>();
            ValidateModernPreferences(preferences);
            var bindings = new Dictionary<int, HotkeyGesture?>();
            var supplied = parameters["bindings"] as JArray;
            if (supplied == null || supplied.Count != Hotkeys.SettingsBindingDefinitions.Length)
                throw new ArgumentException("Include all key bindings.");
            foreach (JObject binding in supplied)
            {
                int action = binding.Value<int>("action");
                if (!Hotkeys.SettingsBindingDefinitions.Any(definition => definition.ActionIndex == action) || bindings.ContainsKey(action))
                    throw new ArgumentException("Unknown or duplicate key binding.");
                int key = binding.Value<int>("key"), modifiers = binding.Value<int>("modifiers");
                if ((key & ~(int)Keys.KeyCode) != 0 || (modifiers & ~(int)Keys.Modifiers) != 0)
                    throw new ArgumentException("Invalid shortcut keys.");
                if (key == 0) bindings.Add(action, null);
                else if (HotkeyGesture.TryCreate((Keys)key, (Keys)modifiers, out HotkeyGesture gesture)) bindings.Add(action, gesture);
                else throw new ArgumentException("Choose a key other than a modifier.");
            }
            var previous = AppPreferences.Load();
            if (!preferences.EnableMultiClient && OpenClientCount > 1)
                throw new InvalidOperationException("Close additional clients before disabling multi-client mode.");
            string warning = null;
            if (preferences.AllowUnlimitedClients && !previous.AllowUnlimitedClients)
                warning = "Remove the six-client limit? Additional clients can exhaust memory in this 32-bit process.";
            if (preferences.UsePrereleaseUpdates && !previous.UsePrereleaseUpdates)
                warning = (warning ?? "") + " Enable experimental updates? Prereleases may contain regressions.";
            if (preferences.GameEngine == GameEngineKind.Ruffle && previous.GameEngine != GameEngineKind.Ruffle)
                warning = (warning ?? "") + " Select native Ruffle after a full application restart? Game and bot compatibility may differ.";
            if (preferences.RenderingProfile == FlashRenderingProfile.Gpu && previous.RenderingProfile != FlashRenderingProfile.Gpu)
                warning = (warning ?? "") + " Use experimental GPU presentation? Some systems may show corrupted graphics or instability.";
            if (warning != null && !ConfirmWorkbench("Confirm experimental settings", warning))
                return new JObject { ["cancelled"] = true };
            GameRuntimeManager.ValidateSelection(preferences.GameEngine);
            Hotkeys.SaveSettingsBindings(bindings);
            AppPreferences.Save(preferences);
            ApplyPreferences();
            return new JObject { ["saved"] = true,
                ["message"] = "Settings saved. Interface and launch behavior changes apply after restart; game runtime changes require a full application restart." };
        }

        private bool ConfirmWorkbench(string title, string message)
        {
            return DarkMessageBox.Show(this, message, title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal const string DefaultPluginSource = @"using System;
using System.Threading;
using System.Threading.Tasks;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class MyPlugin : PluginBase
{
    public override string Name => ""My first plugin"";

    public override async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var bot = await Context.Bot.GetSnapshotAsync();
            Context.Log(bot.Name + "": "" + (bot.IsRunning ? ""running"" : ""stopped""));
            await Context.DelayAsync(1000, token);
        }
    }

    public override async Task TestAsync(CancellationToken token)
    {
        if (!Context.IsTestMode) throw new Exception(""Expected the simulated bot."");
        await Context.Bot.StartAsync();
        var bot = await Context.Bot.GetSnapshotAsync();
        if (!bot.IsRunning) throw new Exception(""Start failed."");
        await Context.Bot.StopAsync();
        if ((await Context.Bot.GetSnapshotAsync()).IsRunning) throw new Exception(""Stop failed."");
        Context.Log(""Bot start/stop assertions passed."");
    }
}";
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Grimoire.Utils;
using DarkUI.Forms;
using Grimoire.Clients;
using Grimoire.PluginSdk;
using Grimoire.UI;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Tools.Plugins
{
    public class GrimoirePlugin
    {
        public static List<GrimoirePlugin> LoadedPlugins = new List<GrimoirePlugin>();

        private readonly string _pluginPath;

        private IGrimoirePlugin _plugin;
        private IPlugin sdkPlugin;
        private CancellationTokenSource cancellation;
        private Task execution;
        private CancellationTokenRegistration sessionCancellation;
        private bool stopping;
        internal string PluginPath => _pluginPath;
        internal Guid? BoundSessionId { get; private set; }
        internal string State => sdkPlugin != null && stopping ? (execution != null && !execution.IsCompleted ? "Stopping" : "Stopped")
            : LastError != null ? "Failed" : sdkPlugin == null ? "Loaded"
            : execution == null ? (cancellation.IsCancellationRequested ? "Stopped" : "Starting")
            : execution.IsCompleted ? "Stopped" : cancellation.IsCancellationRequested ? "Stopping" : "Running";

        public string Name
        {
            get;
        }

        public string Author => sdkPlugin?.Author ?? _plugin?.Author ?? string.Empty;

        public string Description => sdkPlugin?.Description ?? _plugin?.Description ?? string.Empty;

        public string LastError
        {
            get;
            private set;
        }

        public GrimoirePlugin(string dllFilePath)
        {
            _pluginPath = dllFilePath;
            Name = Path.GetFileName(dllFilePath);
        }

        private Type[] TryGetTypes(Assembly asm)
        {
            try
            {
                return asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where((Type t) => t != null).ToArray();
            }
        }

        public bool Load() => LoadCore(null, false);

        internal bool Load(ClientSession targetSession) => LoadCore(targetSession, true);

        private bool LoadCore(ClientSession targetSession, bool explicitTarget)
        {
            LastError = null;
            stopping = false;
            try
            {
                if (!File.Exists(_pluginPath))
                {
                    LastError = "Could not find file: " + _pluginPath;
                    return false;
                }
                string normalizedPath = Path.GetFullPath(_pluginPath);
                GrimoirePlugin existing = LoadedPlugins.FirstOrDefault(plugin =>
                    string.Equals(Path.GetFullPath(plugin._pluginPath), normalizedPath, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    LastError = "This plugin is already loaded: " + Name;
                    return false;
                }
                Assembly asm = Assembly.LoadFile(_pluginPath);
                Type[] source;
                if ((source = TryGetTypes(asm)) == null)
                {
                    LastError = "Unable to retrieve any types in the assembly.";
                    return false;
                }
                Type type;
                if (source.Any(candidate => candidate.IsDefined(typeof(PluginEntryAttribute), false)))
                {
                    if (explicitTarget && (targetSession == null || targetSession.IsDisposed))
                        throw new InvalidOperationException("Select a live client before loading an SDK plugin.");
                    sdkPlugin = PluginStudio.CreatePlugin(asm);
                    cancellation = new CancellationTokenSource();
                    // Startup discovery precedes client construction. Defer SDK activation
                    // until the remaining synchronous startup stages have created the client.
                    Root root = Root.Instance;
                    if (root == null) throw new InvalidOperationException("The application is not ready for plugins.");
                    BoundSessionId = targetSession?.Id;
                    root.BeginInvoke(new Action(() => StartSdkPlugin(root, explicitTarget ? targetSession : root.ClientSessions?.ActiveSession)));
                    LoadedPlugins.Add(this);
                    return true;
                }
                if ((type = source.FirstOrDefault((Type t) => t.IsDefined(typeof(GrimoirePluginEntry), inherit: true))) == null)
                {
                    LastError = "Could not find a class marked with the GrimoirePluginEntry attribute.";
                    return false;
                }
                if (type.IsAbstract || !typeof(IGrimoirePlugin).IsAssignableFrom(type)
                    || type.GetConstructor(Type.EmptyTypes) == null)
                    throw new InvalidOperationException("The plugin entry must be concrete, implement IGrimoirePlugin, and have a public parameterless constructor.");
                _plugin = (IGrimoirePlugin)Activator.CreateInstance(type);
                _plugin.Load();
                LoadedPlugins.Add(this);
                return true;
            }
            catch (Exception ex)
            {
                try { _plugin?.Unload(); sdkPlugin?.Dispose(); cancellation?.Dispose(); } catch { }
                LastError = "Failure! This is either not a Grimoire plugin, or its code does not conform to the Grimoire standard.\n" + ex.Message + "\n" + ex.StackTrace;
                return false;
            }
        }

        public bool Unload()
        {
            try
            {
                if (sdkPlugin != null)
                {
                    stopping = true;
                    cancellation.Cancel();
                    if (execution != null && !execution.IsCompleted)
                    {
                        LastError = "Stopping the plugin. Wait for cooperative cancellation, then click Unload again.";
                        return false;
                    }
                    sdkPlugin.Dispose();
                    sessionCancellation.Dispose();
                    cancellation.Dispose();
                    sdkPlugin = null;
                }
                else _plugin.Unload();
                LoadedPlugins.Remove(this);
                return true;
            }
            catch (Exception ex)
            {
                stopping = false;
                LastError = "Failed to unload plugin!\n" + ex.Message + "\n" + ex.StackTrace;
                return false;
            }
        }

        private void StartSdkPlugin(Root root, ClientSession session)
        {
            if (cancellation == null || cancellation.IsCancellationRequested || sdkPlugin == null) return;
            if (session == null || session.IsDisposed)
            { LastError = "The plugin's client is no longer available."; cancellation.Cancel(); return; }
            BoundSessionId = session.Id;
            if (session != null) sessionCancellation = session.LifetimeToken.Register(() => cancellation.Cancel());
            string dataName = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(Name), "[^A-Za-z0-9_]", "_");
            if (dataName.Length > 40) dataName = dataName.Substring(0, 40);
            using (var hash = System.Security.Cryptography.SHA256.Create())
                dataName += "_" + BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Name.ToLowerInvariant())))
                    .Replace("-", "").Substring(0, 12);
            var context = new PluginContext(root, session, false, "Plugin_" + dataName,
                message => LogForm.Instance.AppendScript("[Plugin " + Name + "] " + message + "\r\n"), cancellation.Token);
            execution = Task.Run(async () =>
            {
                try
                {
                    sdkPlugin.Initialize(context);
                    await sdkPlugin.RunAsync(cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception exception)
                {
                    LastError = exception.GetBaseException().Message;
                    context.Log("Plugin failed: " + LastError);
                }
                finally
                {
                    try { cancellation.Cancel(); }
                    catch (Exception) { LastError = "A plugin cancellation callback failed during cleanup."; }
                }
            });
        }
    }
}

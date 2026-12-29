using Grimoire.Clients;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grimoire.Tools.Plugins
{
    // Accessed on the UI thread. Browser requests use IDs, never filesystem paths.
    internal sealed class PluginCatalog
    {
        private sealed class Entry
        {
            public string Id, Path, Name, Description;
            public bool Official;
        }
        private readonly List<Entry> entries = new List<Entry>();
        public PluginCatalog(string applicationDirectory)
        {
            entries.Add(new Entry { Id = "official-mcp", Name = "Official MCP", Official = true,
                Description = "Connect an AI client to 30 SDK tools. Start the local server from its control window.",
                Path = Path.Combine(applicationDirectory, "OfficialPlugins", "Grimoire.Official.Mcp.dll") });
            entries.Add(new Entry { Id = "official-control-center", Name = "Control Center", Official = true,
                Description = "Control client options, map travel, combat and bank loading through the SDK.",
                Path = Path.Combine(applicationDirectory, "OfficialPlugins", "Grimoire.Official.ControlCenter.dll") });
        }
        private static bool SamePath(string first, string second) => string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        private GrimoirePlugin FindLoaded(Entry entry) => GrimoirePlugin.LoadedPlugins.FirstOrDefault(plugin => SamePath(plugin.PluginPath, entry.Path));
        private static string Bounded(string value, int length) => string.IsNullOrEmpty(value) ? "" : value.Substring(0, Math.Min(value.Length, length));
        public JObject GetState()
        {
            foreach (var plugin in GrimoirePlugin.LoadedPlugins.ToArray())
                if (!entries.Any(entry => SamePath(entry.Path, plugin.PluginPath)) && entries.Count < 64)
                    AddPickedFile(plugin.PluginPath);
            return new JObject { ["plugins"] = new JArray(entries.Select(entry =>
            {
                var loaded = FindLoaded(entry);
                return new JObject { ["id"] = entry.Id, ["name"] = entry.Name, ["official"] = entry.Official,
                    ["description"] = entry.Official ? entry.Description : Bounded(loaded?.Description, 480),
                    ["author"] = entry.Official ? "Grimoire Exodus" : Bounded(loaded?.Author, 120),
                    ["available"] = File.Exists(entry.Path), ["loaded"] = loaded != null,
                    ["state"] = loaded?.State ?? "Not loaded", ["sessionId"] = loaded?.BoundSessionId?.ToString() };
            })) };
        }
        public void AddPickedFile(string path)
        {
            if (!string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new ArgumentException("Choose an existing plugin DLL.");
            if (entries.Any(entry => SamePath(entry.Path, path))) return;
            if (entries.Count >= 64) throw new InvalidOperationException("The plugin list is full. Restart Grimoire to clear browsed files.");
            entries.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Path = Path.GetFullPath(path),
                Name = Bounded(Path.GetFileNameWithoutExtension(path), 120) });
        }
        private Entry Require(string id) => entries.FirstOrDefault(entry => entry.Id == id)
            ?? throw new ArgumentException("Choose a plugin from the manager.");
        public JObject Load(string id, ClientSession session)
        {
            var entry = Require(id);
            if (FindLoaded(entry) != null) throw new InvalidOperationException("This plugin is already loaded. Unload it before loading again.");
            if (entry.Official && (session == null || session.IsDisposed)) throw new InvalidOperationException("Choose a client for this plugin.");
            if (!new GrimoirePlugin(entry.Path).Load(session))
                throw new InvalidOperationException("The plugin could not load. Check that it is a compatible, trusted Grimoire DLL.");
            return GetState();
        }
        public JObject Unload(string id)
        {
            var plugin = FindLoaded(Require(id));
            if (plugin == null) throw new InvalidOperationException("This plugin is not loaded.");
            if (!plugin.Unload() && plugin.State != "Stopping") throw new InvalidOperationException("Plugin cleanup failed. Review the plugin before trying again.");
            return GetState();
        }
    }
}

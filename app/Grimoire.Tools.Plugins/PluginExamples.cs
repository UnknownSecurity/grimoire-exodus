using System;
using System.IO;

namespace Grimoire.Tools.Plugins
{
    internal static class PluginExamples
    {
        internal static string Read(string name)
        {
            if (!string.Equals(name, "BotRunMonitor", StringComparison.Ordinal))
                throw new ArgumentException("Unknown plugin example.");
            using (var stream = typeof(PluginExamples).Assembly.GetManifestResourceStream("Grimoire.PluginExamples.BotRunMonitor.cs"))
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
        }
    }
}

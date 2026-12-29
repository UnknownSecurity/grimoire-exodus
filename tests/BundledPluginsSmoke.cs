using Grimoire.PluginSdk;
using Grimoire.UI;
using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Threading;

internal static class BundledPluginsSmoke
{
    private static int Main(string[] arguments)
    {
        try
        {
            foreach (string path in arguments)
            {
                Assembly assembly = Assembly.LoadFile(Path.GetFullPath(path));
                if (assembly.GetReferencedAssemblies().Any(reference => reference.Name == "Grimoire"))
                    throw new Exception("A bundled plugin bypasses the public SDK.");
                var entry = assembly.GetTypes().Single(type => type.IsDefined(typeof(PluginEntryAttribute), false));
                using (var plugin = (IPlugin)Activator.CreateInstance(entry))
                using (var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
                {
                    var context = (IPluginContext)Activator.CreateInstance(typeof(Root).Assembly.GetType("Grimoire.Tools.Plugins.PluginContext"),
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                        new object[] { null, null, true, "BundledPluginTest", (Action<string>)(message => { }), lifetime.Token }, null);
                    plugin.Initialize(context);
                    plugin.TestAsync(lifetime.Token).GetAwaiter().GetResult();
                    lifetime.Cancel();
                }
            }
            Console.WriteLine("PASS: both bundled DLLs load through the public SDK and pass their simulator self-tests.");
            return 0;
        }
        catch (Exception) { Console.Error.WriteLine("FAIL: bundled official plugin load or simulator self-test."); return 1; }
    }
}

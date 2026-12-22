using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Grimoire.Clients
{
    internal sealed class RuffleRuntimePackage
    {
        internal string Version { get; }
        internal string Commit { get; }
        internal string ArchiveSha256 { get; }
        internal IDictionary<string, string> Files { get; }
        internal RuffleRuntimePackage(JToken data)
        {
            Version = data.Value<string>("version"); Commit = data.Value<string>("commit");
            ArchiveSha256 = data.Value<string>("archiveSha256");
            if (!Regex.IsMatch(Version ?? "", @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(Commit ?? "", "^[a-f0-9]{40}$")
                || !Regex.IsMatch(ArchiveSha256 ?? "", "^[A-F0-9]{64}$")) throw new InvalidDataException("Invalid embedded Ruffle package identity.");
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in ((JObject)data["files"]).Properties())
            {
                string hash = item.Value.Value<string>();
                if (!Regex.IsMatch(item.Name, @"^[A-Za-z0-9_.-]+$") || item.Name.Contains("..")
                    || !Regex.IsMatch(hash ?? "", "^[A-F0-9]{64}$")) throw new InvalidDataException("Invalid embedded Ruffle file pin.");
                files.Add(item.Name, hash);
            }
            if (files.Count < 4 || files.Count > 16 || !files.ContainsKey("ruffle.js")
                || !files.ContainsKey("LICENSE_MIT") || !files.ContainsKey("LICENSE_APACHE")) throw new InvalidDataException("Incomplete embedded Ruffle package.");
            Files = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(files);
        }
    }

    internal static class RuffleRuntimeCatalog
    {
        private static readonly JObject Manifest = Read();
        private static readonly RuffleRuntimePackage[] Packages = ((JArray)Manifest["packages"])
            .Select(data => new RuffleRuntimePackage(data)).ToArray();
        internal static RuffleRuntimePackage Default => Packages.Single(package => package.Version == Manifest.Value<string>("defaultVersion"));
        internal static RuffleRuntimePackage Selected { get; } = Select();
        private static RuffleRuntimePackage Select()
        {
            string experiment = Environment.GetEnvironmentVariable("GRIMOIRE_RUFFLE_RUNTIME_EXPERIMENT");
            if (string.IsNullOrEmpty(experiment)) return Default;
            return Packages.SingleOrDefault(package => package.Version == experiment)
                ?? throw new InvalidOperationException("The requested Ruffle runtime experiment is not pinned.");
        }
        private static JObject Read()
        {
            using (Stream stream = typeof(RuffleRuntimeCatalog).Assembly.GetManifestResourceStream("Grimoire.RufflePackages.json"))
            using (var reader = new StreamReader(stream))
            {
                var data = JObject.Parse(reader.ReadToEnd());
                if (data.Value<int>("schemaVersion") != 1) throw new InvalidDataException("Unsupported embedded Ruffle catalog.");
                return data;
            }
        }
    }
}

using Grimoire.PluginSdk;
using Grimoire.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Tools.Plugins
{
    // A convenience service, not a security boundary for full-trust plugin code.
    internal sealed class PluginStorage : IPluginStorage
    {
        private readonly string directory;
        private readonly CancellationToken lifetime;
        private readonly Dictionary<string, string> memory;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public PluginStorage(string directory, bool simulated, CancellationToken lifetime)
        {
            this.directory = directory;
            this.lifetime = lifetime;
            if (simulated) memory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static void ValidateKey(string key)
        {
            if (key == null || key.Length > PluginStorageLimits.MaximumKeyCharacters
                || !Regex.IsMatch(key, @"\A[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z0-9_-]+)?\z")
                || Regex.IsMatch(key, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase))
                throw new ArgumentException("Use a leaf key of up to 64 letters, digits, underscores or hyphens, with an optional extension.", nameof(key));
        }

        private string Resolve(string key)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, key);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0
                || ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Plugin storage does not follow redirected entries.");
            return path;
        }

        private async Task<T> Execute<T>(string key, CancellationToken token, Func<T> operation)
        {
            ValidateKey(key);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime))
            {
                await gate.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() =>
                    {
                        linked.Token.ThrowIfCancellationRequested();
                        return operation();
                    }, linked.Token).ConfigureAwait(false);
                }
                finally { gate.Release(); }
            }
        }

        public Task<string> ReadTextAsync(string key, CancellationToken cancellationToken)
            => Execute(key, cancellationToken, () =>
            {
                if (memory != null) return memory.TryGetValue(key, out string value) ? value : null;
                string path = Resolve(key);
                if (!File.Exists(path)) return null;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > PluginStorageLimits.MaximumBytes) throw new InvalidDataException("Plugin text exceeds 64 KiB.");
                    var bytes = new byte[PluginStorageLimits.MaximumBytes + 1];
                    int count = 0, read;
                    while (count < bytes.Length && (read = stream.Read(bytes, count, bytes.Length - count)) > 0) count += read;
                    if (count > PluginStorageLimits.MaximumBytes) throw new InvalidDataException("Plugin text exceeds 64 KiB.");
                    return Utf8.GetString(bytes, 0, count);
                }
            });

        public Task WriteTextAsync(string key, string value, CancellationToken cancellationToken)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (Utf8.GetByteCount(value) > PluginStorageLimits.MaximumBytes) throw new ArgumentException("Plugin text exceeds 64 KiB.", nameof(value));
            return Execute(key, cancellationToken, () =>
            {
                if (memory != null) memory[key] = value;
                else AtomicFile.WriteAllText(Resolve(key), value);
                return true;
            });
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
            => Execute(key, cancellationToken, () =>
            {
                if (memory != null) memory.Remove(key);
                else File.Delete(Resolve(key));
                return true;
            });
    }
}

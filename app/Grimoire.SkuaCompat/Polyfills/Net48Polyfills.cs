using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace System.Collections.Generic
{
    public static class KeyValuePairExtensions
    {
        public static void Deconstruct<TKey, TValue>(
            this KeyValuePair<TKey, TValue> kvp,
            out TKey key,
            out TValue value)
        {
            key = kvp.Key;
            value = kvp.Value;
        }
    }

    /// <summary>
    /// net48 karsiligi olmayan CollectionExtensions.GetValueOrDefault (IReadOnlyDictionary) uyarlamasi.
    /// </summary>
    public static class Net48CollectionExtensions
    {
        public static TValue GetValueOrDefault<TKey, TValue>(
            this IReadOnlyDictionary<TKey, TValue> dictionary,
            TKey key)
        {
            TValue value;
            return dictionary.TryGetValue(key, out value) ? value : default(TValue);
        }

        public static TValue GetValueOrDefault<TKey, TValue>(
            this IReadOnlyDictionary<TKey, TValue> dictionary,
            TKey key,
            TValue defaultValue)
        {
            TValue value;
            return dictionary.TryGetValue(key, out value) ? value : defaultValue;
        }
    }
}

namespace System
{
    public static class StringNet48Extensions
    {
        public static bool Contains(this string source, string value, StringComparison comparisonType)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            return source.IndexOf(value, comparisonType) >= 0;
        }

        public static string[] Split(this string source, char separator, StringSplitOptions options = StringSplitOptions.None)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            return source.Split(new[] { separator }, options);
        }

        public static string[] Split(this string source, char separator, int count, StringSplitOptions options = StringSplitOptions.None)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            return source.Split(new[] { separator }, count, options);
        }

        public static string[] Split(this string source, string separator, StringSplitOptions options = StringSplitOptions.None)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            return source.Split(new[] { separator }, options);
        }

        public static string[] Split(this string source, string separator, int count, StringSplitOptions options = StringSplitOptions.None)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            return source.Split(new[] { separator }, count, options);
        }

        public static bool EndsWith(this string source, char value)
        {
            if (string.IsNullOrEmpty(source))
                return false;

            return source[source.Length - 1] == value;
        }

        public static bool StartsWith(this string source, char value)
        {
            if (string.IsNullOrEmpty(source))
                return false;

            return source[0] == value;
        }
    }
}

namespace System.Net.Http
{
    public static class HttpClientNet48Extensions
    {
        public static async Task<string> GetStringAsync(
            this HttpClient client,
            string requestUri,
            CancellationToken cancellationToken)
        {
            if (client == null)
                throw new ArgumentNullException(nameof(client));

            using (HttpResponseMessage response = await client.GetAsync(requestUri, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
    }
}

namespace Skua.Core.Utils
{
    /// <summary>
    /// LINQ DistinctBy polyfills for net48. Host projelerinde System.Linq'i kirletmemek
    /// icin Skua.Core.Utils altinda tutulur; betikler bu ad alanini global using ile alir.
    /// </summary>
    public static class Net48LinqExtensions
    {
        public static void ForEach<T>(this IEnumerable<T> source, Action<T> action)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            foreach (T item in source)
                action(item);
        }

        public static IEnumerable<TSource> TakeLast<TSource>(this IEnumerable<TSource> source, int count)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (count <= 0)
                return Enumerable.Empty<TSource>();

            return TakeLastIterator(source, count);
        }

        private static IEnumerable<TSource> TakeLastIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            var queue = new Queue<TSource>(count);
            foreach (TSource item in source)
            {
                if (queue.Count == count)
                    queue.Dequeue();
                queue.Enqueue(item);
            }

            while (queue.Count > 0)
                yield return queue.Dequeue();
        }

        public static IEnumerable<(TFirst First, TSecond Second)> Zip<TFirst, TSecond>(
            this IEnumerable<TFirst> first,
            IEnumerable<TSecond> second)
        {
            if (first == null)
                throw new ArgumentNullException(nameof(first));
            if (second == null)
                throw new ArgumentNullException(nameof(second));

            return ZipIterator(first, second);
        }

        private static IEnumerable<(TFirst First, TSecond Second)> ZipIterator<TFirst, TSecond>(
            IEnumerable<TFirst> first,
            IEnumerable<TSecond> second)
        {
            using (IEnumerator<TFirst> firstEnumerator = first.GetEnumerator())
            using (IEnumerator<TSecond> secondEnumerator = second.GetEnumerator())
            {
                while (firstEnumerator.MoveNext() && secondEnumerator.MoveNext())
                    yield return (firstEnumerator.Current, secondEnumerator.Current);
            }
        }

        public static IEnumerable<TResult> Select<TResult>(this MatchCollection source, Func<Match, TResult> selector)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (selector == null)
                throw new ArgumentNullException(nameof(selector));

            foreach (Match match in source)
                yield return selector(match);
        }

        public static IEnumerable<Match> Where(this MatchCollection source, Func<Match, bool> predicate)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));

            foreach (Match match in source)
            {
                if (predicate(match))
                    yield return match;
            }
        }

        public static IEnumerable<TSource> DistinctBy<TSource, TKey>(
            this IEnumerable<TSource> source,
            Func<TSource, TKey> keySelector)
        {
            return DistinctBy(source, keySelector, null);
        }

        public static IEnumerable<TSource> DistinctBy<TSource, TKey>(
            this IEnumerable<TSource> source,
            Func<TSource, TKey> keySelector,
            IEqualityComparer<TKey> comparer)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (keySelector == null)
                throw new ArgumentNullException(nameof(keySelector));

            return DistinctByIterator(source, keySelector, comparer);
        }

        private static IEnumerable<TSource> DistinctByIterator<TSource, TKey>(
            IEnumerable<TSource> source,
            Func<TSource, TKey> keySelector,
            IEqualityComparer<TKey> comparer)
        {
            var knownKeys = new HashSet<TKey>(comparer);
            foreach (TSource element in source)
            {
                if (knownKeys.Add(keySelector(element)))
                    yield return element;
            }
        }
    }
}

namespace System.Threading.Tasks
{
    /// <summary>
    /// Task.WaitAsync polyfills for net48 using Task.WhenAny + Task.Delay.
    /// </summary>
    public static class Net48TaskExtensions
    {
        public static async Task WaitAsync(this Task task, TimeSpan timeout)
        {
            if (task == null)
                throw new ArgumentNullException(nameof(task));

            if (task.IsCompleted)
            {
                await task.ConfigureAwait(false);
                return;
            }

            if (timeout == TimeSpan.Zero)
                throw new TimeoutException();

            using (var cts = new CancellationTokenSource())
            {
                Task delayTask = Task.Delay(timeout, cts.Token);
                Task completed = await Task.WhenAny(task, delayTask).ConfigureAwait(false);
                if (completed == task)
                {
                    cts.Cancel();
                    await task.ConfigureAwait(false);
                    return;
                }

                throw new TimeoutException();
            }
        }

        public static async Task WaitAsync(this Task task, CancellationToken cancellationToken)
        {
            if (task == null)
                throw new ArgumentNullException(nameof(task));

            if (task.IsCompleted)
            {
                await task.ConfigureAwait(false);
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!cancellationToken.CanBeCanceled)
            {
                await task.ConfigureAwait(false);
                return;
            }

            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                Task delayTask = Task.Delay(Timeout.Infinite, linkedCts.Token);
                Task completed = await Task.WhenAny(task, delayTask).ConfigureAwait(false);
                if (completed == task)
                {
                    linkedCts.Cancel();
                    await task.ConfigureAwait(false);
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                throw new OperationCanceledException(cancellationToken);
            }
        }

        public static async Task<TResult> WaitAsync<TResult>(this Task<TResult> task, TimeSpan timeout)
        {
            await ((Task)task).WaitAsync(timeout).ConfigureAwait(false);
            return await task.ConfigureAwait(false);
        }

        public static async Task<TResult> WaitAsync<TResult>(this Task<TResult> task, CancellationToken cancellationToken)
        {
            await ((Task)task).WaitAsync(cancellationToken).ConfigureAwait(false);
            return await task.ConfigureAwait(false);
        }
    }
}

namespace Skua.Core.Utils
{
    public static class FileMoveCompat
    {
        public static void Move(string sourceFileName, string destFileName, bool overwrite)
        {
            if (overwrite && File.Exists(destFileName))
            {
                File.Delete(destFileName);
            }

            File.Move(sourceFileName, destFileName);
        }
    }

    public static class Net48Math
    {
        public static int Clamp(int value, int min, int max)
        {
            if (min > max) throw new ArgumentException("min cannot be greater than max.");
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static long Clamp(long value, long min, long max)
        {
            if (min > max) throw new ArgumentException("min cannot be greater than max.");
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static float Clamp(float value, float min, float max)
        {
            if (min > max) throw new ArgumentException("min cannot be greater than max.");
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static double Clamp(double value, double min, double max)
        {
            if (min > max) throw new ArgumentException("min cannot be greater than max.");
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static decimal Clamp(decimal value, decimal min, decimal max)
        {
            if (min > max) throw new ArgumentException("min cannot be greater than max.");
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    public static class Net48File
    {
        public static Task WriteAllBytesAsync(string path, byte[] bytes)
        {
            return Task.Run(() => File.WriteAllBytes(path, bytes));
        }

        public static Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled(cancellationToken);

            return Task.Run(() => File.WriteAllBytes(path, bytes), cancellationToken);
        }
    }

    public static class Net48Os
    {
        public static bool IsWindowsVersionAtLeast(int major)
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT
                && Environment.OSVersion.Version.CompareTo(new Version(major, 0)) >= 0;
        }

        public static bool IsWindowsVersionAtLeast(int major, int minor, int build = 0, int revision = 0)
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT
                && Environment.OSVersion.Version.CompareTo(new Version(major, minor, build, revision)) >= 0;
        }
    }

    public static class Net48Environment
    {
        public static long TickCount64
        {
            get { return Environment.TickCount; }
        }
    }

    public static class Net48Enum
    {
        public static T[] GetValues<T>()
        {
            return (T[])Enum.GetValues(typeof(T));
        }

        public static T Parse<T>(string value)
        {
            return (T)Enum.Parse(typeof(T), value);
        }

        public static T Parse<T>(string value, bool ignoreCase)
        {
            return (T)Enum.Parse(typeof(T), value, ignoreCase);
        }

        public static bool TryParse<T>(string value, out T result)
        {
            try
            {
                result = (T)Enum.Parse(typeof(T), value, true);
                return true;
            }
            catch
            {
                result = default(T);
                return false;
            }
        }

        public static bool TryParse<T>(string value, bool ignoreCase, out T result)
        {
            try
            {
                result = (T)Enum.Parse(typeof(T), value, ignoreCase);
                return true;
            }
            catch
            {
                result = default(T);
                return false;
            }
        }
    }

    public static class Net48Split
    {
        private const int TrimEntriesValue = 2;

        public static string[] Split(string source, char separator, StringSplitOptions options)
        {
            return SplitCore(source, new[] { separator }, options);
        }

        public static string[] Split(string source, char[] separators, StringSplitOptions options)
        {
            return SplitCore(source, separators, options);
        }

        public static string[] Split(string source, string separator, StringSplitOptions options)
        {
            return SplitCore(source, new[] { separator }, options);
        }

        public static string[] Split(string source, string[] separators, StringSplitOptions options)
        {
            return SplitCore(source, separators, options);
        }

        private static string[] SplitCore(string source, string[] separators, StringSplitOptions options)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            bool trim = ((int)options & TrimEntriesValue) != 0;
            bool removeEmpty = (options & StringSplitOptions.RemoveEmptyEntries) != 0;

            string[] parts = source.Split(separators, StringSplitOptions.None);
            if (!trim && !removeEmpty)
                return parts;

            var result = new List<string>(parts.Length);
            foreach (string part in parts)
            {
                string value = trim ? part.Trim() : part;
                if (removeEmpty && value.Length == 0)
                    continue;
                result.Add(value);
            }

            return result.ToArray();
        }

        private static string[] SplitCore(string source, char[] separators, StringSplitOptions options)
        {
            return SplitCore(source, Array.ConvertAll(separators, c => c.ToString()), options);
        }
    }

    public static class Net48Hashes
    {
        public static byte[] Sha256HashData(byte[] source)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                return sha.ComputeHash(source);
            }
        }

        public static byte[] Md5HashData(byte[] source)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                return md5.ComputeHash(source);
            }
        }
    }

    /// <summary>
    /// Thread-safe Random.Shared replacement for net48.
    /// </summary>
    public sealed class Net48Random : Random
    {
        private static readonly Net48Random _shared = new Net48Random();
        private static readonly Random _seedSource = new Random();

        [ThreadStatic]
        private static Random _local;

        private Net48Random()
        {
        }

        public static Net48Random Shared
        {
            get { return _shared; }
        }

        private static Random Local
        {
            get
            {
                Random inst = _local;
                if (inst == null)
                {
                    int seed;
                    lock (_seedSource)
                    {
                        seed = _seedSource.Next();
                    }
                    inst = new Random(seed);
                    _local = inst;
                }
                return inst;
            }
        }

        public override int Next()
        {
            return Local.Next();
        }

        public override int Next(int maxValue)
        {
            return Local.Next(maxValue);
        }

        public override int Next(int minValue, int maxValue)
        {
            return Local.Next(minValue, maxValue);
        }

        public override double NextDouble()
        {
            return Local.NextDouble();
        }

        public override void NextBytes(byte[] buffer)
        {
            Local.NextBytes(buffer);
        }

        protected override double Sample()
        {
            return Local.NextDouble();
        }
    }

    public static class Net48String
    {
        public static string Join(char separator, IEnumerable<string> values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            return string.Join(separator.ToString(), values);
        }

        public static string Join<T>(char separator, IEnumerable<T> values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            return string.Join(separator.ToString(), values);
        }

        public static string Join(char separator, params string[] values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            return string.Join(separator.ToString(), values);
        }

        public static string Join(char separator, params object[] values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));

            return string.Join(separator.ToString(), values);
        }

        public static string Join(char separator, string[] value, int startIndex, int count)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            return string.Join(separator.ToString(), value, startIndex, count);
        }

        public static string Replace(string source, string oldValue, string newValue, StringComparison comparison)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (oldValue == null)
                throw new ArgumentNullException(nameof(oldValue));
            if (oldValue.Length == 0)
                throw new ArgumentException("String cannot be of zero length.", nameof(oldValue));
            if (newValue == null)
                throw new ArgumentNullException(nameof(newValue));

            var builder = new StringBuilder(source.Length);
            int position = 0;
            while (true)
            {
                int index = source.IndexOf(oldValue, position, comparison);
                if (index < 0)
                {
                    builder.Append(source, position, source.Length - position);
                    break;
                }

                builder.Append(source, position, index - position);
                builder.Append(newValue);
                position = index + oldValue.Length;
            }

            return builder.ToString();
        }
    }

    public static class Net48Http
    {
        public static HttpResponseMessage Send(HttpClient client, HttpRequestMessage request)
        {
            if (client == null)
                throw new ArgumentNullException(nameof(client));
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            return client.SendAsync(request).GetAwaiter().GetResult();
        }

        public static HttpResponseMessage Send(HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (client == null)
                throw new ArgumentNullException(nameof(client));
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            return client.SendAsync(request, cancellationToken).GetAwaiter().GetResult();
        }
    }

    public static class Net48ProcessArguments
    {
        public static void Add(ProcessStartInfo startInfo, string argument)
        {
            if (startInfo == null)
                throw new ArgumentNullException(nameof(startInfo));

            string quoted = Quote(argument);
            startInfo.Arguments = startInfo.Arguments.Length == 0
                ? quoted
                : startInfo.Arguments + " " + quoted;
        }

        private static string Quote(string argument)
        {
            if (argument == null)
                return "\"\"";

            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return argument;

            return "\"" + argument.Replace("\"", "\\\"") + "\"";
        }
    }

    public static class Net48Process
    {
        public static void KillTree(Process process)
        {
            if (process == null)
                throw new ArgumentNullException(nameof(process));

            process.Kill();
        }
    }

    public sealed class Net48EnumerationOptions
    {
        public bool RecurseSubdirectories { get; set; }
        public bool IgnoreInaccessible { get; set; } = true;
        public FileAttributes AttributesToSkip { get; set; }
        public bool ReturnSpecialDirectories { get; set; }
        public int BufferSize { get; set; } = 4096;
    }

    public static class Net48Directory
    {
        public static IEnumerable<string> EnumerateFiles(string path, string searchPattern, Net48EnumerationOptions options)
        {
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (searchPattern == null)
                throw new ArgumentNullException(nameof(searchPattern));

            return EnumerateFilesIterator(path, searchPattern, options ?? new Net48EnumerationOptions());
        }

        private static IEnumerable<string> EnumerateFilesIterator(string path, string searchPattern, Net48EnumerationOptions options)
        {
            var pending = new Stack<string>();
            pending.Push(path);

            while (pending.Count > 0)
            {
                string current = pending.Pop();
                string[] files;
                string[] directories;

                try
                {
                    files = Directory.GetFiles(current, searchPattern);
                    directories = options.RecurseSubdirectories
                        ? Directory.GetDirectories(current)
                        : new string[0];
                }
                catch (UnauthorizedAccessException)
                {
                    if (options.IgnoreInaccessible)
                        continue;
                    throw;
                }
                catch (DirectoryNotFoundException)
                {
                    if (options.IgnoreInaccessible)
                        continue;
                    throw;
                }

                foreach (string file in files)
                {
                    if ((File.GetAttributes(file) & options.AttributesToSkip) == 0)
                        yield return file;
                }

                foreach (string directory in directories)
                {
                    if ((File.GetAttributes(directory) & options.AttributesToSkip) == 0)
                        pending.Push(directory);
                }
            }
        }
    }

    public static class Net48Path
    {
        public static string GetRelativePath(string relativeTo, string path)
        {
            if (relativeTo == null)
                throw new ArgumentNullException(nameof(relativeTo));
            if (relativeTo.Length == 0)
                throw new ArgumentException("The path is empty.", nameof(relativeTo));
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (path.Length == 0)
                throw new ArgumentException("The path is empty.", nameof(path));

            string fullFrom = Path.GetFullPath(relativeTo);
            string fullTo = Path.GetFullPath(path);

            string rootFrom = Path.GetPathRoot(fullFrom) ?? string.Empty;
            string rootTo = Path.GetPathRoot(fullTo) ?? string.Empty;
            StringComparison cmp = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!string.Equals(rootFrom, rootTo, cmp))
                return fullTo;

            string[] fromSegments = SplitPathSegments(fullFrom, rootFrom);
            string[] toSegments = SplitPathSegments(fullTo, rootTo);

            int common = 0;
            int minLength = Math.Min(fromSegments.Length, toSegments.Length);
            while (common < minLength && string.Equals(fromSegments[common], toSegments[common], cmp))
            {
                common++;
            }

            if (common == fromSegments.Length && common == toSegments.Length)
                return ".";

            var parts = new List<string>();
            for (int i = common; i < fromSegments.Length; i++)
                parts.Add("..");
            for (int i = common; i < toSegments.Length; i++)
                parts.Add(toSegments[i]);

            return string.Join(Path.DirectorySeparatorChar.ToString(), parts);
        }

        private static string[] SplitPathSegments(string fullPath, string root)
        {
            string remainder = root.Length > 0 && fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? fullPath.Substring(root.Length)
                : fullPath;

            remainder = remainder.Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (remainder.Length == 0)
                return new string[0];

            return remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}

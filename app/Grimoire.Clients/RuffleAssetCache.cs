using Grimoire.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;

namespace Grimoire.Clients
{
    internal static class RuffleAssetOptions
    {
        internal static bool PublicCacheEnabled { get; private set; }
        internal static void Configure(string[] arguments)
        { PublicCacheEnabled = arguments != null && arguments.Contains("--ruffle-public-asset-cache"); }
    }

    /// <summary>Per-client public response experiment. Global quotas account for captures and active readers too.</summary>
    internal sealed class RuffleAssetCache : IDisposable
    {
        internal const int MaximumEntryBytes = 512 * 1024;
        internal const int MaximumClientBytes = 8 * 1024 * 1024;
        internal const int MaximumClientEntries = 64;
        internal const int MaximumProcessBytes = 32 * 1024 * 1024;
        internal const int MaximumProcessEntries = 256;
        internal const int MaximumFreshSeconds = 60;
        private static readonly object quotaSync = new object();
        private static int processBytes, processEntries;
        private readonly object sync = new object();
        private readonly Dictionary<string, LinkedListNode<Entry>> entries = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.Ordinal);
        private readonly LinkedList<Entry> lru = new LinkedList<Entry>();
        private readonly Action<PerformanceMetric, double> record;
        private int bytes;
        private bool disposed;

        internal RuffleAssetCache(Action<PerformanceMetric, double> record) { this.record = record; }

        internal static bool IsCandidate(Uri uri, string method, int bodyLength, IDictionary<string, string> headers, CookieContainer cookies)
        {
            if (uri.Scheme != "https" || !uri.Host.Equals("game.aq.com", StringComparison.OrdinalIgnoreCase)
                || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
                || method != "GET" || bodyLength != 0 || !string.IsNullOrEmpty(uri.Query)
                || !uri.AbsolutePath.StartsWith("/game/gamefiles/", StringComparison.Ordinal)
                || uri.AbsolutePath.IndexOf('%') >= 0 || headers.ContainsKey("Range")
                || headers.ContainsKey("Cookie") || headers.ContainsKey("Authorization")
                || headers.ContainsKey("Cache-Control") || headers.ContainsKey("Pragma")
                || headers.ContainsKey("If-None-Match") || headers.ContainsKey("If-Modified-Since")
                || headers.ContainsKey("If-Match") || headers.ContainsKey("If-Unmodified-Since") || headers.ContainsKey("If-Range")
                || cookies.GetCookieHeader(uri).Length != 0) return false;
            string extension = System.IO.Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            return extension == ".swf" || extension == ".png" || extension == ".jpg" || extension == ".jpeg"
                || extension == ".gif" || extension == ".webp";
        }

        internal static int FreshSeconds(Uri uri, HttpWebResponse response, double responseDelaySeconds)
        {
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength <= 0 || response.ContentLength > MaximumEntryBytes
                || !string.IsNullOrEmpty(response.Headers["Set-Cookie"]) || !string.IsNullOrEmpty(response.Headers["Vary"])
                || !string.IsNullOrEmpty(response.ContentEncoding) || !string.IsNullOrEmpty(response.Headers["Content-Range"])
                || !string.IsNullOrEmpty(response.Headers["Location"])) return 0;
            string type = (response.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            string extension = System.IO.Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (!((extension == ".swf" && type == "application/x-shockwave-flash")
                || (extension == ".png" && type == "image/png") || ((extension == ".jpg" || extension == ".jpeg") && type == "image/jpeg")
                || (extension == ".gif" && type == "image/gif") || (extension == ".webp" && type == "image/webp"))) return 0;
            bool isPublic = false; long maxAge = -1;
            foreach (string part in (response.Headers["Cache-Control"] ?? "").Split(','))
            {
                string directive = part.Trim(); string name = directive.Split('=')[0].Trim();
                if (name.Equals("private", StringComparison.OrdinalIgnoreCase) || name.Equals("no-store", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("no-cache", StringComparison.OrdinalIgnoreCase)) return 0;
                if (directive.Equals("public", StringComparison.OrdinalIgnoreCase)) isPublic = true;
                if (name.Equals("max-age", StringComparison.OrdinalIgnoreCase))
                {
                    int equals = directive.IndexOf('='); long value;
                    if (maxAge >= 0 || equals < 0 || !long.TryParse(directive.Substring(equals + 1).Trim().Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out value)) return 0;
                    maxAge = value;
                }
            }
            if (!isPublic || maxAge <= 0) return 0;
            long age = 0;
            if (response.Headers["Age"] != null && !long.TryParse(response.Headers["Age"], NumberStyles.None, CultureInfo.InvariantCulture, out age)) return 0;
            DateTimeOffset date;
            if (response.Headers["Date"] == null || !DateTimeOffset.TryParse(response.Headers["Date"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out date)) return 0;
            double apparentAge = Math.Max(0, (DateTimeOffset.UtcNow - date).TotalSeconds);
            double remaining = maxAge - Math.Max(age + responseDelaySeconds, apparentAge);
            return (int)Math.Max(0, Math.Min(MaximumFreshSeconds, remaining));
        }

        internal Entry Get(string key)
        {
            lock (sync)
            {
                LinkedListNode<Entry> node;
                if (disposed || !entries.TryGetValue(key, out node)) return null;
                if (Stopwatch.GetTimestamp() >= node.Value.Expires)
                { Remove(node); record?.Invoke(PerformanceMetric.AssetCacheExpired, 1); return null; }
                lru.Remove(node); lru.AddLast(node); node.Value.AddReference(); return node.Value;
            }
        }

        internal Entry BeginCapture(int length)
        {
            if (length < 1 || length > MaximumEntryBytes) return null;
            lock (sync)
            {
                if (disposed) return null;
                while (lru.Count != 0 && (bytes + length > MaximumClientBytes || entries.Count >= MaximumClientEntries))
                { Remove(lru.First); record?.Invoke(PerformanceMetric.AssetCacheEvictions, 1); }
                lock (quotaSync)
                {
                    if (processEntries >= MaximumProcessEntries || length > MaximumProcessBytes - processBytes)
                    { record?.Invoke(PerformanceMetric.AssetCacheAdmissionRejected, 1); return null; }
                    processEntries++; processBytes += length;
                }
            }
            try { return new Entry(length); }
            catch (OutOfMemoryException) { ReleaseQuota(length); return null; }
        }

        internal bool Store(string key, Entry capture, string contentType, IDictionary<string, string> headers, long expires)
        {
            lock (sync)
            {
                if (disposed || Stopwatch.GetTimestamp() >= expires) return false;
                LinkedListNode<Entry> previous;
                if (entries.TryGetValue(key, out previous)) Remove(previous);
                while (lru.Count != 0 && (bytes + capture.Data.Length > MaximumClientBytes || entries.Count >= MaximumClientEntries))
                { Remove(lru.First); record?.Invoke(PerformanceMetric.AssetCacheEvictions, 1); }
                capture.Key = key; capture.ContentType = contentType; capture.Headers = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase); capture.Expires = expires;
                capture.AddReference(); entries.Add(key, lru.AddLast(capture)); bytes += capture.Data.Length;
                record?.Invoke(PerformanceMetric.AssetCacheStores, 1); record?.Invoke(PerformanceMetric.AssetCacheRetainedBytes, bytes);
                return true;
            }
        }

        private void Remove(LinkedListNode<Entry> node)
        {
            entries.Remove(node.Value.Key); lru.Remove(node); bytes -= node.Value.Data.Length; node.Value.Dispose();
            record?.Invoke(PerformanceMetric.AssetCacheRetainedBytes, bytes);
        }

        public void Dispose()
        {
            lock (sync) { if (disposed) return; disposed = true; while (lru.Count != 0) Remove(lru.First); }
        }

        private static void ReleaseQuota(int length) { lock (quotaSync) { processEntries--; processBytes -= length; } }

        internal sealed class Entry : IDisposable
        {
            internal readonly byte[] Data;
            internal string Key, ContentType;
            internal Dictionary<string, string> Headers;
            internal long Expires;
            private int references = 1;
            internal Entry(int length) { Data = new byte[length]; }
            internal void AddReference() { Interlocked.Increment(ref references); }
            public void Dispose() { if (Interlocked.Decrement(ref references) == 0) ReleaseQuota(Data.Length); }
        }
    }
}

using HtmlAgilityPack;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Utils
{
    // Public read-only feeds, deliberately separate from the verified installer feed.
    public static class HomeContentService
    {
        public const string ReleasesUrl = "https://github.com/UnknownSecurity/grimoire-exodus/releases";
        public const string CalendarUrl = "https://www.artix.com/calendar/";
        private const int MaximumResponseBytes = 4 * 1024 * 1024;
        private static readonly HttpClient Client = CreateClient();
        private static readonly SemaphoreSlim ReleaseGate = new SemaphoreSlim(1, 1);
        private static readonly SemaphoreSlim CalendarGate = new SemaphoreSlim(1, 1);
        private static JObject releasesCache, calendarCache;
        private static DateTime releasesAt, calendarAt;

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Grimoire-Exodus/1.9.0");
            client.Timeout = TimeSpan.FromSeconds(25);
            return client;
        }

        private static async Task<string> FetchAsync(string url, bool github, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (github)
                {
                    request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                }
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(25));
                    using (var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
                            throw new InvalidOperationException("The public feed exceeds its response limit.");
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = new System.IO.MemoryStream())
                        {
                            byte[] buffer = new byte[8192];
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                            {
                                if (output.Length + read > MaximumResponseBytes)
                                    throw new InvalidOperationException("The public feed exceeds its response limit.");
                                output.Write(buffer, 0, read);
                            }
                            return Encoding.UTF8.GetString(output.ToArray());
                        }
                    }
                }
            }
        }

        public static async Task<JObject> GetReleasesAsync(CancellationToken token)
        {
            await ReleaseGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (releasesCache != null && DateTime.UtcNow - releasesAt < TimeSpan.FromMinutes(10))
                    return (JObject)releasesCache.DeepClone();
                var releases = new JArray();
                bool more = false;
                // Pagination includes historical, prerelease and source-only releases.
                // Bound total work and explicitly disclose if the API contains more.
                for (int page = 1; page <= 10; page++)
                {
                    string json = await FetchAsync("https://api.github.com/repos/UnknownSecurity/grimoire-exodus/releases?per_page=100&page=" + page, true, token).ConfigureAwait(false);
                    JArray raw;
                    using (var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None })
                        raw = JArray.Load(reader);
                    foreach (JToken release in ParseReleases(raw)) releases.Add(release);
                    more = raw.Count == 100;
                    if (!more) break;
                }
                releasesAt = DateTime.UtcNow;
                releasesCache = new JObject { ["releases"] = releases, ["source"] = ReleasesUrl,
                    ["fetchedAt"] = releasesAt.ToString("o"), ["hasMore"] = more };
                return (JObject)releasesCache.DeepClone();
            }
            finally { ReleaseGate.Release(); }
        }

        public static JArray ParseReleases(JArray items)
        {
            var result = new JArray();
            foreach (JObject item in items.OfType<JObject>().Take(100))
            {
                if (item.Value<bool?>("draft") == true) continue;
                string url = item.Value<string>("html_url");
                if (!IsSourceUrl(url) || !url.StartsWith(ReleasesUrl + "/", StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new JObject
                {
                    ["id"] = item.Value<string>("id") ?? item.Value<string>("tag_name"),
                    ["tag"] = Bound(item.Value<string>("tag_name"), 128),
                    ["name"] = Bound(item.Value<string>("name") ?? item.Value<string>("tag_name"), 256),
                    ["body"] = item.Value<string>("body") ?? "",
                    ["publishedAt"] = item.Value<string>("published_at"),
                    ["prerelease"] = item.Value<bool?>("prerelease") == true,
                    ["url"] = url
                });
            }
            return result;
        }

        public static async Task<JObject> GetCalendarAsync(CancellationToken token)
        {
            await CalendarGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (calendarCache != null && DateTime.UtcNow - calendarAt < TimeSpan.FromMinutes(15))
                    return (JObject)calendarCache.DeepClone();
                string html = await FetchAsync(CalendarUrl, false, token).ConfigureAwait(false);
                JArray events = ParseCalendar(html);
                if (events.Count == 0) throw new InvalidOperationException("The official calendar's format could not be read. Open the source calendar or try again later.");
                calendarAt = DateTime.UtcNow;
                calendarCache = new JObject { ["events"] = events, ["source"] = CalendarUrl,
                    ["fetchedAt"] = calendarAt.ToString("o"), ["datePolicy"] = "Official calendar dates; schedules may change." };
                return (JObject)calendarCache.DeepClone();
            }
            finally { CalendarGate.Release(); }
        }

        public static JArray ParseCalendar(string html)
        {
            if (html == null || html.Length > MaximumResponseBytes) throw new ArgumentException("Calendar input is too large.");
            var document = new HtmlDocument();
            document.LoadHtml(html);
            var events = new List<JObject>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Extract strings and ISO dates only. Never evaluate downloaded JavaScript.
            var pattern = new Regex(@"\{\s*title\s*:\s*'(?<title>(?:\\.|[^'\\])*)'\s*,\s*url\s*:\s*'(?<url>[^']+)'\s*(?:\+\s*'[^']*')?\s*,\s*start\s*:\s*'(?<date>\d{4}-\d{2}-\d{2})'(?<tail>[^{}]*?)\}",
                RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(2));
            foreach (HtmlNode script in document.DocumentNode.SelectNodes("//script[not(@src)]")?.AsEnumerable() ?? Enumerable.Empty<HtmlNode>())
            {
                if (events.Count >= 2000) break;
                string text = script.InnerText;
                if (!text.Contains("fullCalendar") || !Regex.IsMatch(text, @"\bevents\s*:\s*\[")) continue;
                foreach (Match match in pattern.Matches(text))
                {
                    string title = HtmlEntity.DeEntitize(DecodeJavaScriptString(match.Groups["title"].Value));
                    string date = match.Groups["date"].Value;
                    string url = match.Groups["url"].Value;
                    if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(7);
                    if (title.Length == 0 || title.Length > 1000 || !IsSourceUrl(url) || !url.StartsWith(CalendarUrl, StringComparison.OrdinalIgnoreCase)
                        || !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime start)) continue;
                    if (!seen.Add(date + "|" + url + "|" + title)) continue;
                    Match endMatch = Regex.Match(match.Groups["tail"].Value, @"\bend\s*:\s*'(\d{4}-\d{2}-\d{2})'");
                    string end = null;
                    if (endMatch.Success && DateTime.TryParseExact(endMatch.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateTime endDate) && endDate > start) end = endDate.ToString("yyyy-MM-dd");
                    string kind = title.IndexOf("boost", StringComparison.OrdinalIgnoreCase) >= 0 ? "Boost"
                        : Regex.IsMatch(title, "update|release", RegexOptions.IgnoreCase) ? "Release" : "Event";
                    events.Add(new JObject { ["title"] = title, ["date"] = date, ["endExclusive"] = end,
                        ["kind"] = kind, ["url"] = url });
                    if (events.Count >= 2000) break;
                }
            }
            return new JArray(events.OrderBy(item => item.Value<string>("date")).ThenBy(item => item.Value<string>("title")));
        }

        private static string DecodeJavaScriptString(string value)
        {
            var decoded = new StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c != '\\' || ++i >= value.Length) { decoded.Append(c); continue; }
                c = value[i];
                if ((c == 'u' || c == 'x') && i + (c == 'u' ? 4 : 2) < value.Length)
                {
                    int count = c == 'u' ? 4 : 2;
                    if (int.TryParse(value.Substring(i + 1, count), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                    { decoded.Append((char)code); i += count; continue; }
                }
                decoded.Append(c == 'n' ? '\n' : c == 'r' ? '\r' : c == 't' ? '\t' : c);
            }
            return decoded.ToString();
        }

        public static bool IsSourceUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
            return (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                    && (uri.AbsolutePath.Equals("/UnknownSecurity/grimoire-exodus", StringComparison.OrdinalIgnoreCase)
                        || uri.AbsolutePath.StartsWith("/UnknownSecurity/grimoire-exodus/", StringComparison.OrdinalIgnoreCase)))
                || ((uri.Host.Equals("www.artix.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("artix.com", StringComparison.OrdinalIgnoreCase))
                    && uri.AbsolutePath.StartsWith("/calendar/", StringComparison.OrdinalIgnoreCase));
        }
        private static string Bound(string value, int maximum) => string.IsNullOrEmpty(value) ? "" : value.Length <= maximum ? value : value.Substring(0, maximum);
    }
}

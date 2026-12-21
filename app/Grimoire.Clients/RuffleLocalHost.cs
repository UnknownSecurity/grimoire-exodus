using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Grimoire.Utils;

namespace Grimoire.Clients
{
    /// <summary>
    /// Per-client, loopback-only origin for Ruffle, AQW assets, and raw-socket
    /// WebSocket tunnels. It intentionally exposes no general-purpose proxy.
    /// </summary>
    internal sealed class RuffleLocalHost : IDisposable
    {
        private const int MaximumHeaderBytes = 32768;
        private const int MaximumRequestBodyBytes = 8 * 1024 * 1024;
        private const int MaximumWebSocketMessageBytes = 4 * 1024 * 1024;
        private static readonly Uri OfficialGameBase = new Uri("https://game.aq.com/game/");

        private readonly TcpListener listener;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        private readonly object clientsSync = new object();
        private readonly SemaphoreSlim connectionLimit = new SemaphoreSlim(24, 24);
        private readonly CookieContainer cookies = new CookieContainer();
        private readonly string runtimeDirectory;
        private readonly byte[] swf;
        private readonly byte[] index;
        private readonly RuffleServerMap serverMap;
        private readonly Func<Uri, HttpWebRequest> requestFactory;
        private readonly RuffleAssetCache assetCache;
        internal bool AssetCacheEnabled => assetCache != null;
        private bool disposed;
        internal PerformanceCapture Diagnostics { get; set; }

        public RuffleLocalHost(string runtimeDirectory, byte[] swf, string indexHtml, RuffleServerMap serverMap)
            : this(runtimeDirectory, swf, indexHtml, serverMap, 0)
        {
        }

        public RuffleLocalHost(
            string runtimeDirectory,
            byte[] swf,
            string indexHtml,
            RuffleServerMap serverMap,
            int preferredPort)
            : this(runtimeDirectory, swf, indexHtml, serverMap, preferredPort, RuffleAssetOptions.PublicCacheEnabled,
                uri => (HttpWebRequest)WebRequest.Create(uri))
        {
        }

        internal RuffleLocalHost(string runtimeDirectory, byte[] swf, string indexHtml, RuffleServerMap serverMap,
            int preferredPort, bool enablePublicCache, Func<Uri, HttpWebRequest> requestFactory)
        {
            if (string.IsNullOrWhiteSpace(runtimeDirectory))
                throw new ArgumentException("A Ruffle runtime directory is required.", nameof(runtimeDirectory));
            if (swf == null || swf.Length == 0)
                throw new ArgumentException("The AQW client SWF is empty.", nameof(swf));
            if (string.IsNullOrWhiteSpace(indexHtml))
                throw new ArgumentException("The Ruffle host page is empty.", nameof(indexHtml));

            this.runtimeDirectory = Path.GetFullPath(runtimeDirectory);
            this.swf = (byte[])swf.Clone();
            this.serverMap = serverMap ?? throw new ArgumentNullException(nameof(serverMap));
            this.requestFactory = requestFactory ?? throw new ArgumentNullException(nameof(requestFactory));
            if (enablePublicCache) assetCache = new RuffleAssetCache((metric, value) => Diagnostics?.Record(metric, value));
            Token = CreateToken();
            listener = StartLoopbackListener(preferredPort);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            index = Encoding.UTF8.GetBytes(indexHtml.Replace("__BASE_URL__", BaseUrl));
            _ = Task.Run((Func<Task>)AcceptLoopAsync);
        }

        private static TcpListener StartLoopbackListener(int preferredPort)
        {
            if (preferredPort >= 1024 && preferredPort <= 65535)
            {
                TcpListener preferred = new TcpListener(IPAddress.Loopback, preferredPort);
                try
                {
                    preferred.Start(32);
                    return preferred;
                }
                catch (SocketException)
                {
                    preferred.Stop();
                }
            }

            TcpListener fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start(32);
            return fallback;
        }

        public int Port { get; }

        public string Token { get; }

        public string BaseUrl => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture)
            + "/" + Token + "/";

        private async Task AcceptLoopAsync()
        {
            while (!cancellation.IsCancellationRequested)
            {
                TcpClient client = null;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    PerformanceStamp admission = Diagnostics?.Stamp() ?? default(PerformanceStamp);
                    await connectionLimit.WaitAsync(cancellation.Token).ConfigureAwait(false);
                    Diagnostics?.Duration(PerformanceMetric.AdapterAdmissionWaitMs, admission);
                    lock (clientsSync)
                        clients.Add(client);
                    _ = HandleClientAndReleaseAsync(client);
                }
                catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
                {
                    client?.Dispose();
                    return;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    client?.Dispose();
                    return;
                }
                catch
                {
                    client?.Dispose();
                    if (!cancellation.IsCancellationRequested)
                        await Task.Delay(50).ConfigureAwait(false);
                }
            }
        }

        private async Task HandleClientAndReleaseAsync(TcpClient client)
        {
            try
            {
                await HandleClientAsync(client).ConfigureAwait(false);
            }
            catch
            {
                // The adapter is fail-closed. Bridge-level failures are
                // surfaced by Ruffle/AQW without recording private traffic.
            }
            finally
            {
                lock (clientsSync)
                    clients.Remove(client);
                client.Dispose();
                connectionLimit.Release();
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            client.NoDelay = true;
            NetworkStream stream = client.GetStream();
            HttpRequest request;
            using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token))
            using (readTimeout.Token.Register(client.Close))
            {
                readTimeout.CancelAfter(30000);
                request = await ReadRequestAsync(stream, readTimeout.Token).ConfigureAwait(false);
            }
            if (request == null)
                return;

            string routePrefix = "/" + Token + "/";
            if (!request.PathAndQuery.StartsWith(routePrefix, StringComparison.Ordinal))
            {
                await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            string route = request.PathAndQuery.Substring(routePrefix.Length);
            int queryIndex = route.IndexOf('?');
            string routePath = queryIndex < 0 ? route : route.Substring(0, queryIndex);
            if (string.Equals(routePath, "socket", StringComparison.OrdinalIgnoreCase)
                || routePath.StartsWith("socket/", StringComparison.OrdinalIgnoreCase))
            {
                await HandleWebSocketAsync(stream, request, routePath).ConfigureAwait(false);
                return;
            }

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token))
            using (timeout.Token.Register(client.Close))
            {
                timeout.CancelAfter(30000);
                await HandleHttpRequestAsync(stream, request, route, routePath, timeout.Token).ConfigureAwait(false);
            }
        }

        private async Task HandleHttpRequestAsync(NetworkStream stream, HttpRequest request, string route, string routePath, CancellationToken token)
        {

            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            if (string.Equals(routePath, string.Empty, StringComparison.Ordinal)
                || string.Equals(routePath, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", index, null).ConfigureAwait(false);
                return;
            }
            if (string.Equals(routePath, "client.swf", StringComparison.OrdinalIgnoreCase))
            {
                await WriteResponseAsync(stream, 200, "OK", "application/x-shockwave-flash", swf, null).ConfigureAwait(false);
                return;
            }
            if (routePath.StartsWith("ruffle/", StringComparison.OrdinalIgnoreCase))
            {
                await ServeRuffleFileAsync(stream, routePath.Substring("ruffle/".Length), token).ConfigureAwait(false);
                return;
            }
            if (route.StartsWith("game/", StringComparison.OrdinalIgnoreCase))
            {
                await ProxyOfficialGameRequestAsync(stream, request, route.Substring("game/".Length), token).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
        }

        private async Task ServeRuffleFileAsync(NetworkStream stream, string name, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(name)
                || name.IndexOf('/') >= 0
                || name.IndexOf('\\') >= 0
                || name.Contains("..")
                || !RuffleEngineAvailability.IsRequiredRuntimeFile(name))
            {
                await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            string path = Path.GetFullPath(Path.Combine(runtimeDirectory, name));
            if (!string.Equals(Path.GetDirectoryName(path), runtimeDirectory, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(path))
            {
                await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            string contentType = name.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase)
                ? "application/wasm"
                : name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                    ? "application/javascript; charset=utf-8"
                    : "text/plain; charset=utf-8";
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await RuffleAssetStreaming.WriteHeadersAsync(stream, 200, "OK", contentType, file.Length, null, token).ConfigureAwait(false);
                Diagnostics?.Record(PerformanceMetric.AssetStreamBufferBytes, RuffleAssetStreaming.BufferBytes);
                await RuffleAssetStreaming.CopyAsync(file, stream, file.Length, null, token, null).ConfigureAwait(false);
            }
        }

        private async Task ProxyOfficialGameRequestAsync(NetworkStream clientStream, HttpRequest request, string relative, CancellationToken token)
        {
            PerformanceStamp assetStamp = Diagnostics?.Stamp() ?? default(PerformanceStamp);
            try { await ProxyOfficialGameRequestCoreAsync(clientStream, request, relative, token).ConfigureAwait(false); }
            catch { Diagnostics?.Record(PerformanceMetric.AssetFailures, 1); throw; }
            finally { Diagnostics?.Duration(PerformanceMetric.AssetRequestMs, assetStamp); }
        }

        private static bool IsOfficialGameUri(Uri uri)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
                || !uri.Host.Equals(OfficialGameBase.Host, StringComparison.OrdinalIgnoreCase)) return false;
            string decoded = Uri.UnescapeDataString(uri.AbsolutePath);
            return decoded.StartsWith(OfficialGameBase.AbsolutePath, StringComparison.Ordinal)
                && decoded.IndexOf("..", StringComparison.Ordinal) < 0 && decoded.IndexOf('\\') < 0 && decoded.IndexOf('%') < 0;
        }

        private async Task ProxyOfficialGameRequestCoreAsync(NetworkStream clientStream, HttpRequest request, string relative, CancellationToken token)
        {
            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0
                || relative.IndexOf('\\') >= 0)
            {
                await WriteResponseAsync(clientStream, 400, "Bad Request", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            Uri upstream;
            if (!Uri.TryCreate(OfficialGameBase, relative, out upstream) || !IsOfficialGameUri(upstream))
            {
                await WriteResponseAsync(clientStream, 403, "Forbidden", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            bool candidate = assetCache != null && RuffleAssetCache.IsCandidate(upstream, request.Method, request.Body.Length, request.Headers, cookies);
            if (candidate)
            {
                using (RuffleAssetCache.Entry hit = assetCache.Get(upstream.AbsoluteUri))
                {
                    if (hit != null)
                    {
                        await RuffleAssetStreaming.WriteHeadersAsync(clientStream, 200, "OK", hit.ContentType, hit.Data.Length, hit.Headers, token).ConfigureAwait(false);
                        await clientStream.WriteAsync(hit.Data, 0, hit.Data.Length, token).ConfigureAwait(false);
                        Diagnostics?.Record(PerformanceMetric.AssetCacheHits, 1);
                        Diagnostics?.Record(PerformanceMetric.AssetCacheSavedBytes, hit.Data.Length);
                        Diagnostics?.Record(PerformanceMetric.AssetResponseBytes, hit.Data.Length);
                        return;
                    }
                }
                Diagnostics?.Record(PerformanceMetric.AssetCacheMisses, 1);
            }
            else if (assetCache != null) Diagnostics?.Record(PerformanceMetric.AssetCacheBypasses, 1);

            HttpWebRequest proxy = requestFactory(upstream);
            proxy.Method = request.Method;
            proxy.AllowAutoRedirect = false;
            proxy.AutomaticDecompression = DecompressionMethods.None;
            proxy.Timeout = 30000;
            proxy.ReadWriteTimeout = 30000;
            proxy.CachePolicy = new System.Net.Cache.HttpRequestCachePolicy(System.Net.Cache.HttpRequestCacheLevel.BypassCache);
            proxy.UserAgent = "Grimoire-Exodus-Ruffle/1.0";
            // A candidate transfer never picks up another concurrent request's session cookies.
            proxy.CookieContainer = candidate ? new CookieContainer() : cookies;
            if (request.Headers.TryGetValue("Content-Type", out string contentType))
                proxy.ContentType = contentType;
            if (request.Headers.TryGetValue("Range", out string range))
            {
                if (!TryApplyRange(proxy, range))
                {
                    await WriteResponseAsync(clientStream, 400, "Bad Request", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                    return;
                }
            }
            Stopwatch upstreamTime = Stopwatch.StartNew();
            using (token.Register(proxy.Abort))
            {
                if (request.Body.Length > 0)
                {
                    proxy.ContentLength = request.Body.Length;
                    using (Stream body = await proxy.GetRequestStreamAsync().ConfigureAwait(false))
                        await body.WriteAsync(request.Body, 0, request.Body.Length, token).ConfigureAwait(false);
                }

                HttpWebResponse response = null;
                try
                {
                    response = (HttpWebResponse)await proxy.GetResponseAsync().ConfigureAwait(false);
                }
                catch (WebException exception)
                {
                    response = exception.Response as HttpWebResponse;
                    if (response == null)
                    {
                        token.ThrowIfCancellationRequested();
                        Diagnostics?.Record(PerformanceMetric.AssetFailures, 1);
                        await WriteResponseAsync(clientStream, 502, "Bad Gateway", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                        return;
                    }
                }

                using (response)
                using (Stream responseStream = response.GetResponseStream())
                {
                    if ((int)response.StatusCode >= 400) Diagnostics?.Record(PerformanceMetric.AssetFailures, 1);
                    if (candidate)
                    {
                        // Parse against the official origin, including expiry/deletion cookies.
                        foreach (string value in response.Headers.GetValues("Set-Cookie") ?? Array.Empty<string>())
                            try { cookies.SetCookies(upstream, value); } catch (CookieException) { }
                    }
                    bool noBody = response.StatusCode == HttpStatusCode.NoContent || response.StatusCode == HttpStatusCode.NotModified || (int)response.StatusCode == 205;
                    long length = noBody ? 0 : response.ContentLength;
                    if (length > RuffleAssetStreaming.MaximumResponseBytes)
                    {
                        Diagnostics?.Record(PerformanceMetric.AssetFailures, 1);
                        await WriteResponseAsync(clientStream, 502, "Bad Gateway", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                        return;
                    }
                    Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrWhiteSpace(response.Headers[HttpResponseHeader.Location]))
                    {
                        Uri location;
                        if (Uri.TryCreate(upstream, response.Headers[HttpResponseHeader.Location], out location) && IsOfficialGameUri(location))
                        {
                            string local = BaseUrl + "game/" + location.PathAndQuery.Substring(OfficialGameBase.AbsolutePath.Length);
                            headers["Location"] = local;
                        }
                    }
                    CopyResponseHeader(response, headers, "Accept-Ranges");
                    CopyResponseHeader(response, headers, "Content-Range");
                    CopyResponseHeader(response, headers, "ETag");
                    CopyResponseHeader(response, headers, "Last-Modified");
                    CopyResponseHeader(response, headers, "Content-Encoding");
                    int fresh = candidate && cookies.GetCookieHeader(upstream).Length == 0
                        ? RuffleAssetCache.FreshSeconds(upstream, response, upstreamTime.Elapsed.TotalSeconds) : 0;
                    if (candidate && fresh == 0) Diagnostics?.Record(PerformanceMetric.AssetCacheBypasses, 1);
                    long expires = Stopwatch.GetTimestamp() + fresh * Stopwatch.Frequency;
                    using (RuffleAssetCache.Entry capture = fresh > 0 ? assetCache.BeginCapture((int)length) : null)
                    {
                        await RuffleAssetStreaming.WriteHeadersAsync(clientStream, (int)response.StatusCode, response.StatusDescription,
                            response.ContentType, length, headers, token).ConfigureAwait(false);
                        int forwarded = 0;
                        bool complete = false;
                        try
                        {
                            if (!noBody)
                            {
                                Diagnostics?.Record(PerformanceMetric.AssetStreamBufferBytes, RuffleAssetStreaming.BufferBytes);
                                await RuffleAssetStreaming.CopyAsync(responseStream, clientStream, length, capture?.Data, token, count => {
                                    if (forwarded == 0) Diagnostics?.Record(PerformanceMetric.AssetFirstByteMs, upstreamTime.Elapsed.TotalMilliseconds);
                                    forwarded += count;
                                }).ConfigureAwait(false);
                            }
                            complete = true;
                            Diagnostics?.Record(PerformanceMetric.AssetResponseBytes, forwarded);
                            if (capture != null) assetCache.Store(upstream.AbsoluteUri, capture, response.ContentType, headers, expires);
                        }
                        finally { if (!complete) Diagnostics?.Record(PerformanceMetric.AssetPartialResponseBytes, forwarded); }
                    }
                }
            }
        }

        private static bool TryApplyRange(HttpWebRequest request, string value)
        {
            if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || value.IndexOf(',') >= 0) return false;
            string[] ends = value.Substring(6).Split('-'); long start, end;
            if (ends.Length != 2) return false;
            if (ends[0].Length == 0)
            {
                if (!long.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < 1) return false;
                request.AddRange(-end); return true;
            }
            if (!long.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out start)) return false;
            if (ends[1].Length == 0) { request.AddRange(start); return true; }
            if (!long.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < start) return false;
            request.AddRange(start, end); return true;
        }

        private async Task HandleWebSocketAsync(NetworkStream browser, HttpRequest request, string routePath)
        {
            string[] segments = routePath.Split('/');
            if (segments.Length != 2
                || !int.TryParse(segments[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot)
                || !serverMap.TryGetEndpoint(slot, out RuffleServerEndpoint endpoint)
                || !string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase)
                || !request.Headers.TryGetValue("Upgrade", out string upgrade)
                || !string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase)
                || !request.Headers.TryGetValue("Connection", out string connection)
                || !HeaderContainsToken(connection, "Upgrade")
                || !request.Headers.TryGetValue("Sec-WebSocket-Key", out string key)
                || !IsValidWebSocketKey(key)
                || !request.Headers.TryGetValue("Sec-WebSocket-Version", out string version)
                || !string.Equals(version.Trim(), "13", StringComparison.Ordinal)
                || !request.Headers.TryGetValue("Origin", out string origin)
                || !string.Equals(
                    origin,
                    "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture),
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteResponseAsync(browser, 404, "Not Found", "text/plain", Array.Empty<byte>(), null).ConfigureAwait(false);
                return;
            }

            TcpClient game = new TcpClient();
            try
            {
                Task connect = game.ConnectAsync(endpoint.Host, endpoint.Port);
                if (await Task.WhenAny(connect, Task.Delay(10000, cancellation.Token)).ConfigureAwait(false) != connect)
                    throw new TimeoutException();
                await connect.ConfigureAwait(false);
                game.NoDelay = true;

                string accept;
                using (SHA1 sha1 = SHA1.Create())
                {
                    byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(key.Trim() + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"));
                    accept = Convert.ToBase64String(hash);
                }
                byte[] handshake = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\n"
                    + "Upgrade: websocket\r\nConnection: Upgrade\r\n"
                    + "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
                await browser.WriteAsync(handshake, 0, handshake.Length).ConfigureAwait(false);

                using (NetworkStream gameStream = game.GetStream())
                using (CancellationTokenSource relayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token))
                using (SemaphoreSlim browserWrite = new SemaphoreSlim(1, 1))
                {
                    Task inbound = RelayWebSocketToTcpAsync(browser, gameStream, browserWrite, relayCancellation.Token);
                    Task outbound = RelayTcpToWebSocketAsync(gameStream, browser, browserWrite, relayCancellation.Token);
                    await Task.WhenAny(inbound, outbound).ConfigureAwait(false);
                    relayCancellation.Cancel();
                    game.Close();
                    browser.Close();
                    await ObserveRelayCompletionAsync(inbound, outbound).ConfigureAwait(false);
                }
            }
            finally
            {
                game.Dispose();
            }
        }

        private async Task RelayWebSocketToTcpAsync(
            NetworkStream browser,
            NetworkStream game,
            SemaphoreSlim browserWrite,
            CancellationToken cancellationToken)
        {
            using (MemoryStream fragmented = new MemoryStream())
            {
                bool fragmentActive = false;
                while (!cancellationToken.IsCancellationRequested)
                {
                    WebSocketFrame frame = await ReadWebSocketFrameAsync(browser, cancellationToken).ConfigureAwait(false);
                    if (frame.Opcode == 8)
                        return;
                    if (frame.Opcode == 9)
                    {
                        await WriteWebSocketFrameAsync(browser, browserWrite, 10, frame.Payload, cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    if (frame.Opcode == 10)
                        continue;
                    if (frame.Opcode == 1)
                        return;
                    if (frame.Opcode == 2)
                    {
                        if (fragmentActive)
                            return;
                        fragmented.SetLength(0);
                        fragmentActive = !frame.Final;
                        if (frame.Payload.Length > MaximumWebSocketMessageBytes)
                            return;
                        fragmented.Write(frame.Payload, 0, frame.Payload.Length);
                    }
                    else if (frame.Opcode == 0 && fragmentActive)
                    {
                        if (frame.Payload.Length > MaximumWebSocketMessageBytes - fragmented.Length)
                            return;
                        fragmented.Write(frame.Payload, 0, frame.Payload.Length);
                        fragmentActive = !frame.Final;
                    }
                    else
                    {
                        return;
                    }
                    if (!fragmentActive)
                    {
                        byte[] message = fragmented.ToArray();
                        await game.WriteAsync(message, 0, message.Length, cancellationToken).ConfigureAwait(false);
                        Diagnostics?.Record(PerformanceMetric.SocketOutboundBytes, message.Length);
                        fragmented.SetLength(0);
                    }
                }
            }
        }

        private async Task RelayTcpToWebSocketAsync(
            NetworkStream game,
            NetworkStream browser,
            SemaphoreSlim browserWrite,
            CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[16384];
            while (!cancellationToken.IsCancellationRequested)
            {
                int read = await game.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    return;
                byte[] payload = new byte[read];
                Buffer.BlockCopy(buffer, 0, payload, 0, read);
                await WriteWebSocketFrameAsync(browser, browserWrite, 2, payload, cancellationToken).ConfigureAwait(false);
                Diagnostics?.Record(PerformanceMetric.SocketInboundBytes, read);
            }
        }

        private static async Task<WebSocketFrame> ReadWebSocketFrameAsync(Stream stream, CancellationToken cancellationToken)
        {
            byte[] header = new byte[2];
            await ReadExactlyAsync(stream, header, 0, 2, cancellationToken).ConfigureAwait(false);
            bool final = (header[0] & 0x80) != 0;
            bool hasReservedBits = (header[0] & 0x70) != 0;
            int opcode = header[0] & 0x0F;
            bool masked = (header[1] & 0x80) != 0;
            ulong length = (ulong)(header[1] & 0x7F);
            if (hasReservedBits
                || (opcode != 0 && opcode != 1 && opcode != 2 && opcode != 8 && opcode != 9 && opcode != 10))
            {
                throw new IOException("Invalid WebSocket frame.");
            }
            if (!masked)
                throw new IOException("Unmasked WebSocket client frame.");
            if (length == 126)
            {
                byte[] extended = new byte[2];
                await ReadExactlyAsync(stream, extended, 0, 2, cancellationToken).ConfigureAwait(false);
                length = (ulong)((extended[0] << 8) | extended[1]);
            }
            else if (length == 127)
            {
                byte[] extended = new byte[8];
                await ReadExactlyAsync(stream, extended, 0, 8, cancellationToken).ConfigureAwait(false);
                length = 0;
                for (int index = 0; index < extended.Length; index++)
                    length = (length << 8) | extended[index];
            }
            if (length > MaximumWebSocketMessageBytes)
                throw new IOException("WebSocket frame exceeded the safety limit.");
            if (opcode >= 8 && (!final || length > 125))
                throw new IOException("Invalid WebSocket control frame.");

            byte[] mask = new byte[4];
            await ReadExactlyAsync(stream, mask, 0, 4, cancellationToken).ConfigureAwait(false);
            byte[] payload = new byte[(int)length];
            await ReadExactlyAsync(stream, payload, 0, payload.Length, cancellationToken).ConfigureAwait(false);
            for (int index = 0; index < payload.Length; index++)
                payload[index] ^= mask[index % 4];
            return new WebSocketFrame(final, opcode, payload);
        }

        private static async Task ObserveRelayCompletionAsync(params Task[] tasks)
        {
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is ObjectDisposedException
                || exception is OperationCanceledException
                || exception is SocketException)
            {
            }
        }

        private static bool HeaderContainsToken(string value, string token)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            string[] tokens = value.Split(',');
            foreach (string candidate in tokens)
            {
                if (string.Equals(candidate.Trim(), token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsValidWebSocketKey(string value)
        {
            try
            {
                return Convert.FromBase64String(value.Trim()).Length == 16;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static void CopyResponseHeader(
            HttpWebResponse response,
            IDictionary<string, string> headers,
            string name)
        {
            string value = response.Headers[name];
            if (!string.IsNullOrWhiteSpace(value)
                && value.IndexOf('\r') < 0
                && value.IndexOf('\n') < 0)
            {
                headers[name] = value;
            }
        }

        private static async Task WriteWebSocketFrameAsync(
            Stream stream,
            SemaphoreSlim writeLock,
            int opcode,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using (MemoryStream frame = new MemoryStream())
                {
                    frame.WriteByte((byte)(0x80 | opcode));
                    if (payload.Length < 126)
                    {
                        frame.WriteByte((byte)payload.Length);
                    }
                    else if (payload.Length <= ushort.MaxValue)
                    {
                        frame.WriteByte(126);
                        frame.WriteByte((byte)(payload.Length >> 8));
                        frame.WriteByte((byte)payload.Length);
                    }
                    else
                    {
                        frame.WriteByte(127);
                        for (int shift = 56; shift >= 0; shift -= 8)
                            frame.WriteByte((byte)((ulong)payload.Length >> shift));
                    }
                    frame.Write(payload, 0, payload.Length);
                    byte[] bytes = frame.ToArray();
                    await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                writeLock.Release();
            }
        }

        private static async Task<HttpRequest> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
        {
            using (MemoryStream requestBuffer = new MemoryStream())
            {
                byte[] chunk = new byte[4096];
                int headerLength = -1;
                int scanFrom = 0;
                while (headerLength < 0)
                {
                    int read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        return null;
                    int previousLength = (int)requestBuffer.Length;
                    requestBuffer.Write(chunk, 0, read);
                    byte[] buffered = requestBuffer.GetBuffer();
                    headerLength = FindHeaderTerminator(
                        buffered,
                        (int)requestBuffer.Length,
                        Math.Max(0, scanFrom - 3));
                    scanFrom = previousLength + read;
                    if (headerLength < 0 && requestBuffer.Length > MaximumHeaderBytes)
                        throw new IOException("HTTP header exceeded the safety limit.");
                }
                if (headerLength > MaximumHeaderBytes)
                    throw new IOException("HTTP header exceeded the safety limit.");

                byte[] requestBytes = requestBuffer.ToArray();
                string headerText = Encoding.ASCII.GetString(requestBytes, 0, headerLength);
                string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] requestLine = lines[0].Split(' ');
                if (requestLine.Length != 3 || requestLine[1].Length > 8192)
                    throw new IOException("Invalid HTTP request line.");
                Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int index = 1; index < lines.Length && lines[index].Length > 0; index++)
                {
                    int separator = lines[index].IndexOf(':');
                    if (separator <= 0)
                        throw new IOException("Invalid HTTP header.");
                    headers[lines[index].Substring(0, separator).Trim()] = lines[index].Substring(separator + 1).Trim();
                }

                int contentLength = 0;
                if (headers.TryGetValue("Content-Length", out string lengthText)
                    && (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength)
                        || contentLength < 0
                        || contentLength > MaximumRequestBodyBytes))
                {
                    throw new IOException("HTTP request body exceeded the safety limit.");
                }
                byte[] body = new byte[contentLength];
                int bufferedBodyBytes = Math.Min(contentLength, requestBytes.Length - headerLength);
                if (bufferedBodyBytes > 0)
                    Buffer.BlockCopy(requestBytes, headerLength, body, 0, bufferedBodyBytes);
                await ReadExactlyAsync(
                    stream,
                    body,
                    bufferedBodyBytes,
                    body.Length - bufferedBodyBytes,
                    cancellationToken).ConfigureAwait(false);
                return new HttpRequest(requestLine[0], requestLine[1], headers, body);
            }
        }

        private static int FindHeaderTerminator(byte[] buffer, int count, int start)
        {
            for (int index = Math.Max(0, start); index <= count - 4; index++)
            {
                if (buffer[index] == 13
                    && buffer[index + 1] == 10
                    && buffer[index + 2] == 13
                    && buffer[index + 3] == 10)
                {
                    return index + 4;
                }
            }
            return -1;
        }

        private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token)
        {
            while (count > 0)
            {
                int read = await stream.ReadAsync(buffer, offset, count, token).ConfigureAwait(false);
                if (read == 0)
                    throw new EndOfStreamException();
                offset += read;
                count -= read;
            }
        }

        private static async Task WriteResponseAsync(
            Stream stream,
            int status,
            string reason,
            string contentType,
            byte[] body,
            IDictionary<string, string> extraHeaders)
        {
            await RuffleAssetStreaming.WriteHeadersAsync(stream, status, reason, contentType, body.Length, extraHeaders, CancellationToken.None).ConfigureAwait(false);
            if (body.Length > 0)
                await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        }

        private static string CreateToken()
        {
            byte[] bytes = new byte[24];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
                generator.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            cancellation.Cancel();
            assetCache?.Dispose();
            listener.Stop();
            lock (clientsSync)
            {
                foreach (TcpClient client in clients)
                    client.Dispose();
                clients.Clear();
            }
        }

        private sealed class HttpRequest
        {
            public HttpRequest(string method, string pathAndQuery, Dictionary<string, string> headers, byte[] body)
            {
                Method = method;
                PathAndQuery = pathAndQuery;
                Headers = headers;
                Body = body;
            }

            public string Method { get; }
            public string PathAndQuery { get; }
            public Dictionary<string, string> Headers { get; }
            public byte[] Body { get; }
        }

        private sealed class WebSocketFrame
        {
            public WebSocketFrame(bool final, int opcode, byte[] payload)
            {
                Final = final;
                Opcode = opcode;
                Payload = payload;
            }

            public bool Final { get; }
            public int Opcode { get; }
            public byte[] Payload { get; }
        }
    }
}

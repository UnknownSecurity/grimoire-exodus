using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Clients
{
    internal static class RuffleAssetStreaming
    {
        internal const int BufferBytes = 64 * 1024;
        internal const int MaximumResponseBytes = 64 * 1024 * 1024;
        private static readonly byte[] CrLf = Encoding.ASCII.GetBytes("\r\n");
        private static readonly byte[] FinalChunk = Encoding.ASCII.GetBytes("0\r\n\r\n");
        private static readonly HashSet<string> AllowedHeaders = new HashSet<string>(new[] {
            "Location", "Accept-Ranges", "Content-Range", "Content-Encoding", "ETag", "Last-Modified" }, StringComparer.OrdinalIgnoreCase);

        internal static async Task WriteHeadersAsync(Stream destination, int status, string reason, string contentType,
            long length, IDictionary<string, string> headers, CancellationToken token)
        {
            if (length > MaximumResponseBytes || length < -1) throw new InvalidDataException("The asset response exceeded the safety limit.");
            var text = new StringBuilder().Append("HTTP/1.1 ").Append(status).Append(' ').Append(Safe(reason) ? reason : "Response").Append("\r\n")
                .Append("Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Type: ")
                .Append(Safe(contentType) ? contentType : "application/octet-stream").Append("\r\n");
            text.Append(length < 0 ? "Transfer-Encoding: chunked\r\n" : "Content-Length: " + length.ToString(CultureInfo.InvariantCulture) + "\r\n");
            if (headers != null)
                foreach (var pair in headers)
                    if (AllowedHeaders.Contains(pair.Key) && Safe(pair.Value)) text.Append(pair.Key).Append(": ").Append(pair.Value).Append("\r\n");
            text.Append("\r\n");
            byte[] bytes = Encoding.GetEncoding(28591).GetBytes(text.ToString());
            await destination.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
        }

        private static bool Safe(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8192) return false;
            foreach (char c in value) if (c < 32 || c == 127) return false;
            return true;
        }

        internal static async Task<int> CopyAsync(Stream source, Stream destination, long expectedLength,
            byte[] capture, CancellationToken token, Action<int> wrote)
        {
            byte[] buffer = new byte[BufferBytes];
            int total = 0;
            while (true)
            {
                // Probe one byte at the ceiling to distinguish a complete body from overflow.
                int read = await source.ReadAsync(buffer, 0, Math.Min(buffer.Length, MaximumResponseBytes - total + 1), token).ConfigureAwait(false);
                if (read == 0) break;
                if (read > MaximumResponseBytes - total || (expectedLength >= 0 && read > expectedLength - total))
                    throw new InvalidDataException("The asset body exceeded its bounded length.");
                if (expectedLength < 0)
                {
                    byte[] size = Encoding.ASCII.GetBytes(read.ToString("X", CultureInfo.InvariantCulture) + "\r\n");
                    await destination.WriteAsync(size, 0, size.Length, token).ConfigureAwait(false);
                }
                await destination.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                if (expectedLength < 0) await destination.WriteAsync(CrLf, 0, CrLf.Length, token).ConfigureAwait(false);
                if (capture != null) Buffer.BlockCopy(buffer, 0, capture, total, read);
                total += read; wrote?.Invoke(read);
            }
            if (expectedLength >= 0 && total != expectedLength) throw new EndOfStreamException("The asset body ended before its declared length.");
            token.ThrowIfCancellationRequested();
            if (expectedLength < 0) await destination.WriteAsync(FinalChunk, 0, FinalChunk.Length, token).ConfigureAwait(false);
            return total;
        }
    }
}

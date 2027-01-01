using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Skua.Core.Utils;

namespace Skua.Core.Utils
{
    /// <summary>
    /// Clean-room net48 replacement for ReadOnlySpan&lt;char&gt; over a string slice.
    /// Implicitly converts to string so BCL overloads such as int.TryParse and string.Concat bind without span overloads.
    /// </summary>
    public readonly ref struct Net48CharSpan
    {
        private readonly string _source;
        private readonly int _start;
        private readonly int _length;

        public Net48CharSpan(string source, int start, int length)
        {
            if (source == null)
            {
                if (start != 0 || length != 0)
                    throw new ArgumentOutOfRangeException(nameof(start));

                _source = string.Empty;
                _start = 0;
                _length = 0;
                return;
            }

            if (start < 0 || start > source.Length)
                throw new ArgumentOutOfRangeException(nameof(start));
            if (length < 0 || length > source.Length - start)
                throw new ArgumentOutOfRangeException(nameof(length));

            _source = source;
            _start = start;
            _length = length;
        }

        public int Length
        {
            get { return _length; }
        }

        public char this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_length)
                    throw new IndexOutOfRangeException();

                return _source[_start + index];
            }
        }

        public Net48CharSpan Slice(int start)
        {
            if ((uint)start > (uint)_length)
                throw new ArgumentOutOfRangeException(nameof(start));

            return new Net48CharSpan(_source, _start + start, _length - start);
        }

        public Net48CharSpan Slice(int start, int length)
        {
            if ((uint)start > (uint)_length)
                throw new ArgumentOutOfRangeException(nameof(start));
            if ((uint)length > (uint)(_length - start))
                throw new ArgumentOutOfRangeException(nameof(length));

            return new Net48CharSpan(_source, _start + start, length);
        }

        public override string ToString()
        {
            if (_source == null || _length == 0)
                return string.Empty;
            if (_start == 0 && _length == _source.Length)
                return _source;

            return _source.Substring(_start, _length);
        }

        public static implicit operator string(Net48CharSpan value)
        {
            return value.ToString();
        }
    }

    /// <summary>
    /// Clean-room net48 replacement for Memory&lt;byte&gt; / ReadOnlyMemory&lt;byte&gt; backed by a byte array segment.
    /// </summary>
    public readonly struct Net48ByteMemory
    {
        public Net48ByteMemory(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                if (offset != 0 || count != 0)
                    throw new ArgumentOutOfRangeException(nameof(offset));

                Buffer = null;
                Offset = 0;
                Count = 0;
                return;
            }

            if (offset < 0 || offset > buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > buffer.Length - offset)
                throw new ArgumentOutOfRangeException(nameof(count));

            Buffer = buffer;
            Offset = offset;
            Count = count;
        }

        public byte[] Buffer { get; }
        public int Offset { get; }
        public int Count { get; }
    }
}

namespace System
{
    /// <summary>
    /// Extension methods providing net48 AsSpan and AsMemory shims without System.Memory.
    /// </summary>
    public static class Net48SpanExtensions
    {
        public static Net48CharSpan AsSpan(this string text)
        {
            if (text == null)
                return default(Net48CharSpan);

            return new Net48CharSpan(text, 0, text.Length);
        }

        public static Net48CharSpan AsSpan(this string text, int start)
        {
            if (text == null)
            {
                if (start != 0)
                    throw new ArgumentOutOfRangeException(nameof(start));

                return default(Net48CharSpan);
            }

            if (start < 0 || start > text.Length)
                throw new ArgumentOutOfRangeException(nameof(start));

            return new Net48CharSpan(text, start, text.Length - start);
        }

        public static Net48CharSpan AsSpan(this string text, int start, int length)
        {
            if (text == null)
            {
                if (start != 0 || length != 0)
                    throw new ArgumentOutOfRangeException(nameof(start));

                return default(Net48CharSpan);
            }

            return new Net48CharSpan(text, start, length);
        }

        public static Net48ByteMemory AsMemory(this byte[] array)
        {
            if (array == null)
                return default(Net48ByteMemory);

            return new Net48ByteMemory(array, 0, array.Length);
        }

        public static Net48ByteMemory AsMemory(this byte[] array, int start)
        {
            if (array == null)
            {
                if (start != 0)
                    throw new ArgumentOutOfRangeException(nameof(start));

                return default(Net48ByteMemory);
            }

            if (start < 0 || start > array.Length)
                throw new ArgumentOutOfRangeException(nameof(start));

            return new Net48ByteMemory(array, start, array.Length - start);
        }

        public static Net48ByteMemory AsMemory(this byte[] array, int start, int length)
        {
            if (array == null)
            {
                if (start != 0 || length != 0)
                    throw new ArgumentOutOfRangeException(nameof(start));

                return default(Net48ByteMemory);
            }

            return new Net48ByteMemory(array, start, length);
        }
    }
}

namespace System.IO
{
    /// <summary>
    /// Stream async extensions accepting Net48ByteMemory and delegating to net48 array-based overloads.
    /// </summary>
    public static class Net48StreamExtensions
    {
        public static Task WriteAsync(this Stream stream, Net48ByteMemory memory)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (memory.Buffer == null || memory.Count == 0)
                return Task.CompletedTask;

            return stream.WriteAsync(memory.Buffer, memory.Offset, memory.Count);
        }

        public static Task<int> ReadAsync(this Stream stream, Net48ByteMemory memory, CancellationToken token)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (memory.Buffer == null || memory.Count == 0)
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(0);
            }

            return stream.ReadAsync(memory.Buffer, memory.Offset, memory.Count, token);
        }
    }
}

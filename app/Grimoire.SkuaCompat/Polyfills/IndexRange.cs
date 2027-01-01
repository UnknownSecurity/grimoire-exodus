using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System
{
    public readonly struct Index : IEquatable<Index>
    {
        private readonly int _value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Index(int value, bool fromEnd = false)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
            }

            _value = fromEnd ? ~value : value;
        }

        private Index(int value)
        {
            _value = value;
        }

        public static Index Start
        {
            get { return new Index(0); }
        }

        public static Index End
        {
            get { return new Index(~0); }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Index FromStart(int value)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
            }

            return new Index(value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Index FromEnd(int value)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
            }

            return new Index(~value);
        }

        public int Value
        {
            get { return _value < 0 ? ~_value : _value; }
        }

        public bool IsFromEnd
        {
            get { return _value < 0; }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetOffset(int length)
        {
            int offset = _value;
            if (IsFromEnd)
            {
                offset += length + 1;
            }
            return offset;
        }

        public override bool Equals(object value)
        {
            return value is Index other && _value == other._value;
        }

        public bool Equals(Index other)
        {
            return _value == other._value;
        }

        public override int GetHashCode()
        {
            return _value;
        }

        public static implicit operator Index(int value)
        {
            return FromStart(value);
        }

        public override string ToString()
        {
            return IsFromEnd ? "^" + Value.ToString() : ((uint)Value).ToString();
        }
    }

    public readonly struct Range : IEquatable<Range>
    {
        public Index Start { get; }
        public Index End { get; }

        public Range(Index start, Index end)
        {
            Start = start;
            End = end;
        }

        public static Range All
        {
            get { return new Range(Index.Start, Index.End); }
        }

        public static Range StartAt(Index start)
        {
            return new Range(start, Index.End);
        }

        public static Range EndAt(Index end)
        {
            return new Range(Index.Start, end);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public (int Offset, int Length) GetOffsetAndLength(int length)
        {
            int start = Start.GetOffset(length);
            int end = End.GetOffset(length);

            if ((uint)end > (uint)length || (uint)start > (uint)end)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }

            return (start, end - start);
        }

        public override bool Equals(object value)
        {
            return value is Range other && other.Start.Equals(Start) && other.End.Equals(End);
        }

        public bool Equals(Range other)
        {
            return other.Start.Equals(Start) && other.End.Equals(End);
        }

        public override int GetHashCode()
        {
            return Start.GetHashCode() * 31 + End.GetHashCode();
        }

        public override string ToString()
        {
            return Start + ".." + End;
        }
    }
}

namespace Skua.Core.Utils
{
    public static class Net48RangeHelpers
    {
        public static List<T> Slice<T>(List<T> list, Range range)
        {
            if (list == null)
                throw new ArgumentNullException(nameof(list));

            var tuple = range.GetOffsetAndLength(list.Count);
            return list.GetRange(tuple.Offset, tuple.Length);
        }
    }
}

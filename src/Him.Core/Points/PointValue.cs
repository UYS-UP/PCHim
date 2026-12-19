using System;

namespace Him.Core.Points
{
    public enum PointValueKind : byte
    {
        None = 0,
        Bool = 1,
        Int16 = 2,
        UInt16 = 3,
        Int32 = 4,
        UInt32 = 5,
        Int64 = 6,
        UInt64 = 7,
        Float32 = 8,
        Float64 = 9,
        String = 10,
        Bytes = 11
    }

    public readonly struct PointValue : IEquatable<PointValue>
    {
        private readonly ulong _bits;
        private readonly string? _text;
        private readonly byte[]? _bytes;

        private PointValue(PointValueKind kind, ulong bits, string? text, byte[]? bytes)
        {
            Kind = kind;
            _bits = bits;
            _text = text;
            _bytes = bytes;
        }

        public PointValueKind Kind { get; }

        public bool IsEmpty => Kind == PointValueKind.None;

        public static PointValue Empty => default;

        public static PointValue FromBoolean(bool value)
        {
            return new PointValue(PointValueKind.Bool, value ? 1UL : 0UL, null, null);
        }

        public static PointValue FromInt16(short value)
        {
            return new PointValue(PointValueKind.Int16, unchecked((ushort)value), null, null);
        }

        public static PointValue FromUInt16(ushort value)
        {
            return new PointValue(PointValueKind.UInt16, value, null, null);
        }

        public static PointValue FromInt32(int value)
        {
            return new PointValue(PointValueKind.Int32, unchecked((uint)value), null, null);
        }

        public static PointValue FromUInt32(uint value)
        {
            return new PointValue(PointValueKind.UInt32, value, null, null);
        }

        public static PointValue FromInt64(long value)
        {
            return new PointValue(PointValueKind.Int64, unchecked((ulong)value), null, null);
        }

        public static PointValue FromUInt64(ulong value)
        {
            return new PointValue(PointValueKind.UInt64, value, null, null);
        }

        public static PointValue FromSingle(float value)
        {
            return new PointValue(PointValueKind.Float32, unchecked((uint)BitConverter.SingleToInt32Bits(value)), null, null);
        }

        public static PointValue FromDouble(double value)
        {
            return new PointValue(PointValueKind.Float64, unchecked((ulong)BitConverter.DoubleToInt64Bits(value)), null, null);
        }

        public static PointValue FromString(string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return new PointValue(PointValueKind.String, 0, value, null);
        }

        public static PointValue FromBytes(ReadOnlySpan<byte> value)
        {
            return new PointValue(PointValueKind.Bytes, 0, null, value.ToArray());
        }

        public bool GetBoolean()
        {
            EnsureKind(PointValueKind.Bool);
            return _bits != 0;
        }

        public short GetInt16()
        {
            EnsureKind(PointValueKind.Int16);
            return unchecked((short)(ushort)_bits);
        }

        public ushort GetUInt16()
        {
            EnsureKind(PointValueKind.UInt16);
            return (ushort)_bits;
        }

        public int GetInt32()
        {
            EnsureKind(PointValueKind.Int32);
            return unchecked((int)(uint)_bits);
        }

        public uint GetUInt32()
        {
            EnsureKind(PointValueKind.UInt32);
            return (uint)_bits;
        }

        public long GetInt64()
        {
            EnsureKind(PointValueKind.Int64);
            return unchecked((long)_bits);
        }

        public ulong GetUInt64()
        {
            EnsureKind(PointValueKind.UInt64);
            return _bits;
        }

        public float GetSingle()
        {
            EnsureKind(PointValueKind.Float32);
            return BitConverter.Int32BitsToSingle(unchecked((int)(uint)_bits));
        }

        public double GetDouble()
        {
            EnsureKind(PointValueKind.Float64);
            return BitConverter.Int64BitsToDouble(unchecked((long)_bits));
        }

        public string GetString()
        {
            EnsureKind(PointValueKind.String);
            return _text ?? string.Empty;
        }

        public ReadOnlySpan<byte> GetBytes()
        {
            EnsureKind(PointValueKind.Bytes);
            return _bytes ?? Array.Empty<byte>();
        }

        public bool TryGetDouble(out double value)
        {
            switch (Kind)
            {
                case PointValueKind.Bool:
                    value = _bits != 0 ? 1d : 0d;
                    return true;
                case PointValueKind.Int16:
                    value = unchecked((short)(ushort)_bits);
                    return true;
                case PointValueKind.UInt16:
                    value = (ushort)_bits;
                    return true;
                case PointValueKind.Int32:
                    value = unchecked((int)(uint)_bits);
                    return true;
                case PointValueKind.UInt32:
                    value = (uint)_bits;
                    return true;
                case PointValueKind.Int64:
                    value = unchecked((long)_bits);
                    return true;
                case PointValueKind.UInt64:
                    value = _bits;
                    return true;
                case PointValueKind.Float32:
                    value = BitConverter.Int32BitsToSingle(unchecked((int)(uint)_bits));
                    return true;
                case PointValueKind.Float64:
                    value = BitConverter.Int64BitsToDouble(unchecked((long)_bits));
                    return true;
                default:
                    value = 0d;
                    return false;
            }
        }

        public bool Equals(PointValue other)
        {
            if (Kind != other.Kind || _bits != other._bits)
            {
                return false;
            }

            if (Kind == PointValueKind.String)
            {
                return string.Equals(_text, other._text, StringComparison.Ordinal);
            }

            if (Kind == PointValueKind.Bytes)
            {
                var left = _bytes ?? Array.Empty<byte>();
                var right = other._bytes ?? Array.Empty<byte>();
                if (left.Length != right.Length)
                {
                    return false;
                }

                for (var i = 0; i < left.Length; i++)
                {
                    if (left[i] != right[i])
                    {
                        return false;
                    }
                }

                return true;
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is PointValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = ((int)Kind * 397) ^ _bits.GetHashCode();
                if (Kind == PointValueKind.String)
                {
                    hash = (hash * 397) ^ (_text != null ? StringComparer.Ordinal.GetHashCode(_text) : 0);
                }
                else if (Kind == PointValueKind.Bytes && _bytes != null)
                {
                    for (var i = 0; i < _bytes.Length; i++)
                    {
                        hash = (hash * 397) ^ _bytes[i];
                    }
                }

                return hash;
            }
        }

        public static bool operator ==(PointValue left, PointValue right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(PointValue left, PointValue right)
        {
            return !left.Equals(right);
        }

        private void EnsureKind(PointValueKind expected)
        {
            if (Kind != expected)
            {
                throw new InvalidOperationException($"PointValue 类型为 {Kind}，不能按 {expected} 读取。");
            }
        }
    }
}

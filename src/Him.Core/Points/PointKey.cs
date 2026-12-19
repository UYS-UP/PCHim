using System;

namespace Him.Core.Points
{
    public enum PointAccess : byte
    {
        ReadOnly = 0,
        ReadWrite = 1
    }

    public enum PointByteOrder : byte
    {
        BigEndian = 0,
        LittleEndian = 1,
        BigEndianWordSwap = 2,
        LittleEndianByteSwap = 3
    }

    public readonly struct PointKey : IEquatable<PointKey>
    {
        public PointKey(string connectionId, string deviceId, string pointId)
        {
            ConnectionId = connectionId ?? string.Empty;
            DeviceId = deviceId ?? string.Empty;
            PointId = pointId ?? string.Empty;
        }

        public string ConnectionId { get; }

        public string DeviceId { get; }

        public string PointId { get; }

        public bool Equals(PointKey other)
        {
            return string.Equals(ConnectionId, other.ConnectionId, StringComparison.Ordinal) &&
                   string.Equals(DeviceId, other.DeviceId, StringComparison.Ordinal) &&
                   string.Equals(PointId, other.PointId, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is PointKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(ConnectionId);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(DeviceId);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(PointId);
                return hash;
            }
        }

        public static bool operator ==(PointKey left, PointKey right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(PointKey left, PointKey right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return $"{ConnectionId}/{DeviceId}/{PointId}";
        }
    }
}

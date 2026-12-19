using System;

namespace Him.Application.Monitoring
{
    public sealed class TrendSnapshot
    {
        public TrendSnapshot(long version, DateTime[] timestamps, double[] values)
        {
            Version = version;
            Timestamps = timestamps ?? Array.Empty<DateTime>();
            Values = values ?? Array.Empty<double>();
        }

        public long Version { get; }

        public DateTime[] Timestamps { get; }

        public double[] Values { get; }
    }
}

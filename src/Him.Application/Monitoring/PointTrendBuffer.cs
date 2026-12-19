using System;

namespace Him.Application.Monitoring
{
    public sealed class PointTrendBuffer
    {
        public const int DEFAULT_CAPACITY = 600;

        private readonly object _sync = new object();
        private readonly DateTime[] _timestamps;
        private readonly double[] _values;
        private int _start;
        private int _count;
        private long _version;

        public PointTrendBuffer(int capacity = DEFAULT_CAPACITY)
        {
            var actualCapacity = capacity > 0 ? capacity : DEFAULT_CAPACITY;
            _timestamps = new DateTime[actualCapacity];
            _values = new double[actualCapacity];
        }

        public int Capacity => _timestamps.Length;

        public long Version
        {
            get
            {
                lock (_sync)
                {
                    return _version;
                }
            }
        }

        public void Append(DateTime timestampUtc, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return;
            }

            lock (_sync)
            {
                if (_count < _timestamps.Length)
                {
                    var index = (_start + _count) % _timestamps.Length;
                    _timestamps[index] = timestampUtc;
                    _values[index] = value;
                    _count++;
                }
                else
                {
                    _timestamps[_start] = timestampUtc;
                    _values[_start] = value;
                    _start = (_start + 1) % _timestamps.Length;
                }

                _version++;
            }
        }

        public TrendSnapshot GetSnapshot()
        {
            lock (_sync)
            {
                var timestamps = new DateTime[_count];
                var values = new double[_count];
                for (var i = 0; i < _count; i++)
                {
                    var index = (_start + i) % _timestamps.Length;
                    timestamps[i] = _timestamps[index];
                    values[i] = _values[index];
                }

                return new TrendSnapshot(_version, timestamps, values);
            }
        }
    }
}

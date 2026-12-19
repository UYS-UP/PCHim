using System;
using System.Collections.Generic;

namespace Him.Acquisition
{
    internal static class ModbusAcquisitionPlanner
    {
        private const int MAX_REGISTERS_PER_REQUEST = 125;
        private const int MAX_BITS_PER_REQUEST = 2000;

        public static List<ModbusAcquisitionGroup> Build(IReadOnlyList<ModbusAcquisitionPoint> points)
        {
            var buckets = new Dictionary<string, List<ModbusAcquisitionPoint>>(StringComparer.Ordinal);
            foreach (var point in points)
            {
                var key = $"{point.DeviceId}|{point.UnitId}|{point.RegisterType}|{point.IntervalMs}";
                if (!buckets.TryGetValue(key, out var list))
                {
                    list = new List<ModbusAcquisitionPoint>();
                    buckets.Add(key, list);
                }

                list.Add(point);
            }

            var groups = new List<ModbusAcquisitionGroup>();
            foreach (var pair in buckets)
            {
                var items = pair.Value;
                items.Sort((a, b) => a.Address.CompareTo(b.Address));
                var current = new List<ModbusAcquisitionPoint>();
                var currentEnd = 0;
                var start = 0;
                var registerType = items[0].RegisterType;
                var maxQuantity = IsBitRegister(registerType) ? MAX_BITS_PER_REQUEST : MAX_REGISTERS_PER_REQUEST;

                for (var i = 0; i < items.Count; i++)
                {
                    var point = items[i];
                    var pointEnd = point.Address + point.Quantity;
                    if (current.Count == 0)
                    {
                        start = point.Address;
                        currentEnd = pointEnd;
                        current.Add(point);
                        continue;
                    }

                    var mergedEnd = Math.Max(currentEnd, pointEnd);
                    var contiguous = point.Address <= currentEnd;
                    if (contiguous && mergedEnd - start <= maxQuantity)
                    {
                        currentEnd = mergedEnd;
                        current.Add(point);
                        continue;
                    }

                    groups.Add(CreateGroup(pair.Key, items[0].IntervalMs, current, registerType, start, currentEnd - start));
                    current = new List<ModbusAcquisitionPoint> { point };
                    start = point.Address;
                    currentEnd = pointEnd;
                }

                if (current.Count > 0)
                {
                    groups.Add(CreateGroup(pair.Key, items[0].IntervalMs, current, registerType, start, currentEnd - start));
                }
            }

            return groups;
        }

        private static ModbusAcquisitionGroup CreateGroup(
            string bucketKey,
            int intervalMs,
            List<ModbusAcquisitionPoint> points,
            ModbusAcquisitionRegisterType registerType,
            int startAddress,
            int quantity)
        {
            var copy = points.ToArray();
            return new ModbusAcquisitionGroup(
                bucketKey,
                intervalMs,
                copy,
                points[0].DeviceId,
                points[0].UnitId,
                registerType,
                startAddress,
                quantity);
        }

        private static bool IsBitRegister(ModbusAcquisitionRegisterType registerType)
        {
            return registerType == ModbusAcquisitionRegisterType.Coil ||
                   registerType == ModbusAcquisitionRegisterType.DiscreteInput;
        }
    }

    internal static class S7AcquisitionPlanner
    {
        public static List<S7AcquisitionGroup> Build(IReadOnlyList<S7AcquisitionPoint> points)
        {
            var buckets = new Dictionary<string, List<S7AcquisitionPoint>>(StringComparer.Ordinal);
            foreach (var point in points)
            {
                var key = $"{point.DeviceId}|{point.IntervalMs}";
                if (!buckets.TryGetValue(key, out var list))
                {
                    list = new List<S7AcquisitionPoint>();
                    buckets.Add(key, list);
                }

                list.Add(point);
            }

            var groups = new List<S7AcquisitionGroup>();
            foreach (var pair in buckets)
            {
                groups.Add(new S7AcquisitionGroup(pair.Key, pair.Value[0].IntervalMs, pair.Value.ToArray(), pair.Value[0].DeviceId));
            }

            return groups;
        }
    }
}

using System;
using System.Globalization;
using Him.Alarms;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public static class PointValueFormatter
    {
        public static string FormatValue(PointValue value)
        {
            if (value.IsEmpty)
            {
                return "--";
            }

            switch (value.Kind)
            {
                case PointValueKind.Bool:
                    return value.GetBoolean() ? "True" : "False";
                case PointValueKind.Int16:
                    return value.GetInt16().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.UInt16:
                    return value.GetUInt16().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.Int32:
                    return value.GetInt32().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.UInt32:
                    return value.GetUInt32().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.Int64:
                    return value.GetInt64().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.UInt64:
                    return value.GetUInt64().ToString(CultureInfo.InvariantCulture);
                case PointValueKind.Float32:
                    return value.GetSingle().ToString("G7", CultureInfo.InvariantCulture);
                case PointValueKind.Float64:
                    return value.GetDouble().ToString("G", CultureInfo.InvariantCulture);
                case PointValueKind.String:
                    return value.GetString();
                case PointValueKind.Bytes:
                    return BitConverter.ToString(value.GetBytes().ToArray());
                default:
                    return "--";
            }
        }

        public static string FormatQuality(PointQuality quality)
        {
            switch (quality)
            {
                case PointQuality.Good:
                    return "良好";
                case PointQuality.Bad:
                    return "异常";
                case PointQuality.Stale:
                    return "过期";
                default:
                    return "未知";
            }
        }

        public static string FormatAlarmLevel(AlarmLevel level)
        {
            switch (level)
            {
                case AlarmLevel.Critical:
                    return "严重";
                case AlarmLevel.High:
                    return "高";
                case AlarmLevel.Medium:
                    return "中";
                default:
                    return "低";
            }
        }
    }
}

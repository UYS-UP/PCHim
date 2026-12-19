using System;
using System.Collections.Generic;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public static class ConfigEnumOptions
    {
        public static readonly IReadOnlyList<ConnectionTemplateKind> ConnectionTemplates = Create<ConnectionTemplateKind>();
        public static readonly IReadOnlyList<PointAccessJsonConfig> PointAccess = Create<PointAccessJsonConfig>();
        public static readonly IReadOnlyList<PointDataTypeJsonConfig> PointDataType = Create<PointDataTypeJsonConfig>();
        public static readonly IReadOnlyList<PointByteOrderJsonConfig> PointByteOrder = Create<PointByteOrderJsonConfig>();
        public static readonly IReadOnlyList<AlarmLevelJsonConfig> AlarmLevel = Create<AlarmLevelJsonConfig>();
        public static readonly IReadOnlyList<ModbusRegisterTypeJsonConfig> ModbusRegisterType = Create<ModbusRegisterTypeJsonConfig>();
        public static readonly IReadOnlyList<S7AreaJsonConfig> S7Area = Create<S7AreaJsonConfig>();
        public static readonly IReadOnlyList<S7ConnectionTypeJsonConfig> S7ConnectionType = Create<S7ConnectionTypeJsonConfig>();
        public static readonly IReadOnlyList<SerialParityJsonConfig> SerialParity = Create<SerialParityJsonConfig>();
        public static readonly IReadOnlyList<SerialStopBitsJsonConfig> SerialStopBits = Create<SerialStopBitsJsonConfig>();
        public static readonly IReadOnlyList<SerialHandshakeJsonConfig> SerialHandshake = Create<SerialHandshakeJsonConfig>();

        private static IReadOnlyList<T> Create<T>()
            where T : struct
        {
            return Array.AsReadOnly((T[])Enum.GetValues(typeof(T)));
        }
    }
}

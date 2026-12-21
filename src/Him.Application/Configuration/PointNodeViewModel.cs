using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public abstract partial class PointNodeViewModel : ConfigNodeViewModel
    {
        public AlarmThresholdViewModel LowLow { get; } = new AlarmThresholdViewModel();

        public AlarmThresholdViewModel Low { get; } = new AlarmThresholdViewModel();

        public AlarmThresholdViewModel High { get; } = new AlarmThresholdViewModel();

        public AlarmThresholdViewModel HighHigh { get; } = new AlarmThresholdViewModel();

        public override string NodeId => PointId;

        public override string NodeName => Name;

        [ObservableProperty]
        private string pointId = string.Empty;

        [ObservableProperty]
        private string name = string.Empty;

        [ObservableProperty]
        private string description = string.Empty;

        [ObservableProperty]
        private string unit = string.Empty;

        [ObservableProperty]
        private PointAccessJsonConfig access = PointAccessJsonConfig.ReadOnly;

        [ObservableProperty]
        private PointDataTypeJsonConfig dataType = PointDataTypeJsonConfig.UInt16;

        [ObservableProperty]
        private int length;

        [ObservableProperty]
        private PointByteOrderJsonConfig byteOrder = PointByteOrderJsonConfig.BigEndian;

        [ObservableProperty]
        private int intervalMs = 1000;

        [ObservableProperty]
        private bool historyEnabled = true;

        [ObservableProperty]
        private int historyIntervalMs = 1000;

        [ObservableProperty]
        private bool alarmEnabled;

        [ObservableProperty]
        private bool latchUntilAcknowledged = true;

        [ObservableProperty]
        private double deadband;

        [ObservableProperty]
        private int delayMs;

        public abstract PointJsonConfig ToJsonConfig();

        public override bool Matches(string query)
        {
            return Contains(PointId, query) || Contains(Name, query) || Contains(Description, query);
        }

        protected override IEnumerable<ConfigNodeViewModel> EnumerateChildren()
        {
            return Array.Empty<ConfigNodeViewModel>();
        }

        protected void ApplyPointConfig(PointJsonConfig config)
        {
            PointId = config.PointId;
            Name = config.Name;
            Description = config.Description ?? string.Empty;
            Unit = config.Unit ?? string.Empty;
            Access = config.Access;
            DataType = config.DataType;
            Length = config.Length;
            ByteOrder = config.ByteOrder;
            IntervalMs = config.Acquisition?.IntervalMs ?? 1000;
            var history = config.History ?? new PointHistoryJsonConfig();
            HistoryEnabled = history.Enabled;
            HistoryIntervalMs = history.IntervalMs > 0 ? history.IntervalMs : 1000;

            var alarm = config.Alarm;
            AlarmEnabled = alarm?.Enabled ?? false;
            LatchUntilAcknowledged = alarm?.LatchUntilAcknowledged ?? true;
            Deadband = alarm?.Deadband ?? 0;
            DelayMs = alarm?.DelayMs ?? 0;
            var thresholds = alarm?.Thresholds;
            LowLow.Load(thresholds?.LowLow);
            Low.Load(thresholds?.Low);
            High.Load(thresholds?.High);
            HighHigh.Load(thresholds?.HighHigh);
        }

        protected T PopulatePointConfig<T>(T config)
            where T : PointJsonConfig
        {
            config.PointId = PointId;
            config.Name = Name;
            config.Description = Description ?? string.Empty;
            config.Unit = Unit ?? string.Empty;
            config.Access = Access;
            config.DataType = DataType;
            config.Length = Length;
            config.ByteOrder = ByteOrder;
            config.Acquisition = new AcquisitionJsonConfig
            {
                IntervalMs = IntervalMs
            };
            config.History = new PointHistoryJsonConfig
            {
                Enabled = HistoryEnabled,
                IntervalMs = HistoryIntervalMs
            };
            config.Alarm = new AlarmJsonConfig
            {
                Enabled = AlarmEnabled,
                LatchUntilAcknowledged = LatchUntilAcknowledged,
                Deadband = Deadband,
                DelayMs = DelayMs,
                Thresholds = new AlarmThresholdsJsonConfig
                {
                    LowLow = BuildThreshold(LowLow, "lowLow"),
                    Low = BuildThreshold(Low, "low"),
                    High = BuildThreshold(High, "high"),
                    HighHigh = BuildThreshold(HighHigh, "highHigh")
                }
            };
            return config;
        }

        private static AlarmThresholdJsonConfig? BuildThreshold(AlarmThresholdViewModel threshold, string name)
        {
            try
            {
                return threshold.ToJsonConfig();
            }
            catch (FormatException ex)
            {
                throw new FormatException($"阈值 {name} 无效：{ex.Message}", ex);
            }
        }
    }
}

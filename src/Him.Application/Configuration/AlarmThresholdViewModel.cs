using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class AlarmThresholdViewModel : ObservableObject
    {
        [ObservableProperty]
        private string valueText = string.Empty;

        [ObservableProperty]
        private AlarmLevelJsonConfig level = AlarmLevelJsonConfig.Medium;

        public void Load(AlarmThresholdJsonConfig? config)
        {
            if (config == null)
            {
                ValueText = string.Empty;
                Level = AlarmLevelJsonConfig.Medium;
                return;
            }

            ValueText = config.Value.HasValue
                ? config.Value.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            Level = config.Level;
        }

        public AlarmThresholdJsonConfig? ToJsonConfig()
        {
            if (string.IsNullOrWhiteSpace(ValueText))
            {
                return null;
            }

            if (!double.TryParse(ValueText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                double.IsNaN(value) ||
                double.IsInfinity(value))
            {
                throw new FormatException($"报警阈值“{ValueText}”不是有效数字。");
            }

            return new AlarmThresholdJsonConfig
            {
                Value = value,
                Level = Level
            };
        }
    }
}

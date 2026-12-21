using System;

namespace Him.Application.Monitoring
{
    public sealed class PointHistoryRangeOption
    {
        public PointHistoryRangeOption(string label, TimeSpan? duration)
        {
            Label = label;
            Duration = duration;
        }

        public string Label { get; }

        public TimeSpan? Duration { get; }

        public bool IsCustom => !Duration.HasValue;
    }
}

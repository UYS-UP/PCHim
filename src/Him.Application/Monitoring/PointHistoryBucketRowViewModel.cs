namespace Him.Application.Monitoring
{
    public sealed class PointHistoryBucketRowViewModel
    {
        public PointHistoryBucketRowViewModel(
            string timeText,
            string averageText,
            string minimumText,
            string maximumText,
            string sampleCountText)
        {
            TimeText = timeText;
            AverageText = averageText;
            MinimumText = minimumText;
            MaximumText = maximumText;
            SampleCountText = sampleCountText;
        }

        public string TimeText { get; }

        public string AverageText { get; }

        public string MinimumText { get; }

        public string MaximumText { get; }

        public string SampleCountText { get; }
    }
}

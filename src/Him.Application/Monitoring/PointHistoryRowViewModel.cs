namespace Him.Application.Monitoring
{
    public sealed class PointHistoryRowViewModel
    {
        public PointHistoryRowViewModel(string timeText, string valueText, string qualityText, string errorMessage)
        {
            TimeText = timeText;
            ValueText = valueText;
            QualityText = qualityText;
            ErrorMessage = errorMessage;
        }

        public string TimeText { get; }

        public string ValueText { get; }

        public string QualityText { get; }

        public string ErrorMessage { get; }
    }
}

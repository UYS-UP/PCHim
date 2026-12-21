namespace Him.Configuration
{
    public sealed class PointHistoryJsonConfig
    {
        public bool Enabled { get; set; } = true;

        public int IntervalMs { get; set; } = 1000;
    }
}

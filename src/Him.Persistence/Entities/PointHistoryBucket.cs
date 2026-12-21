namespace Him.Persistence.Entities
{
    public sealed class PointHistoryBucket
    {
        public long BucketStartMs { get; set; }

        public double Average { get; set; }

        public double Minimum { get; set; }

        public double Maximum { get; set; }

        public long SampleCount { get; set; }
    }
}

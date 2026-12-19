using System.Collections.Generic;
using Him.Core.Points;

namespace Him.Storage
{
    public sealed class PointUpdateBatch
    {
        public PointUpdateBatch(IReadOnlyList<PointSample> samples)
        {
            var copy = samples == null
                ? new List<PointSample>()
                : new List<PointSample>(samples);
            Samples = copy.AsReadOnly();
        }

        public IReadOnlyList<PointSample> Samples { get; }
    }

    public sealed class PointStorageSnapshot
    {
        public PointStorageSnapshot(IReadOnlyDictionary<PointKey, PointSample> samples, System.DateTimeOffset takenAtUtc)
        {
            Samples = samples;
            TakenAtUtc = takenAtUtc;
        }

        public IReadOnlyDictionary<PointKey, PointSample> Samples { get; }

        public System.DateTimeOffset TakenAtUtc { get; }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Persistence.Repositories
{
    public interface IPointHistoryRepository
    {
        Task InsertBatchAsync(IReadOnlyList<PointHistoryRecord> records, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PointHistoryRecord>> QueryRawAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            int limit,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PointHistoryBucket>> QueryAggregatedAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            long bucketMs,
            int limit,
            CancellationToken cancellationToken = default);

        Task<int> DeleteBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
    }
}

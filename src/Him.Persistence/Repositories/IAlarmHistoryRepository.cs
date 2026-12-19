using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Persistence.Repositories
{
    public interface IAlarmHistoryRepository
    {
        Task UpsertAsync(AlarmHistoryRecord record, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AlarmHistoryRecord>> GetByPointAsync(
            string connectionId,
            string deviceId,
            string pointId,
            int limit = 200,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AlarmHistoryRecord>> GetPendingByConnectionAsync(
            string connectionId,
            CancellationToken cancellationToken = default);

        Task<int> DeleteClosedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
    }
}

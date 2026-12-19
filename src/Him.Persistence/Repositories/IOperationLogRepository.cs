using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Persistence.Repositories
{
    public interface IOperationLogRepository
    {
        Task AddAsync(OperationLogRecord record, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<OperationLogRecord>> GetRecentAsync(int limit = 200, CancellationToken cancellationToken = default);

        Task<int> DeleteBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
    }
}

using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Application.Monitoring
{
    public interface IAlarmHistoryPersistenceService
    {
        void Enqueue(AlarmHistoryRecord record);

        Task FlushAsync(CancellationToken cancellationToken = default);
    }
}

using System.Threading;
using System.Threading.Tasks;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public interface IPointHistoryPersistenceService
    {
        void Enqueue(PointSample sample, MonitoringPointDefinition definition);

        Task FlushAsync(CancellationToken cancellationToken = default);
    }
}

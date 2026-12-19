using System.Threading;
using System.Threading.Tasks;

namespace Him.Application.Auditing
{
    public interface IOperationLogService
    {
        void Log(
            long? userId,
            string username,
            string category,
            string action,
            string target,
            bool success,
            string? detail = null);

        Task FlushAsync(CancellationToken cancellationToken = default);
    }
}

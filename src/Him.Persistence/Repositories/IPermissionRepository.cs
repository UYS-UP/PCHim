using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Persistence.Repositories
{
    public interface IPermissionRepository
    {
        Task<IReadOnlyList<PermissionEntity>> GetAllAsync(CancellationToken cancellationToken = default);
    }
}

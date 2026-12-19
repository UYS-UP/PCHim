using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.InMemory
{
    public sealed class InMemoryPermissionRepository : IPermissionRepository
    {
        private readonly InMemoryIdentityStore _store;

        public InMemoryPermissionRepository(InMemoryIdentityStore store)
        {
            _store = store;
        }

        public Task<IReadOnlyList<PermissionEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.GetAllPermissions());
        }
    }
}

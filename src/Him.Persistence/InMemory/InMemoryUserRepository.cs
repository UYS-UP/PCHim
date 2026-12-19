using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.InMemory
{
    public sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly InMemoryIdentityStore _store;

        public InMemoryUserRepository(InMemoryIdentityStore store)
        {
            _store = store;
        }

        public Task<IReadOnlyList<UserEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.GetAllUsers());
        }

        public Task<UserEntity?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.GetUserById(id));
        }

        public Task<UserEntity?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.GetUserByUsername(username));
        }

        public Task<long> AddAsync(UserEntity user, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.AddUser(user));
        }

        public Task<long> AddWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            var id = _store.AddUser(user);
            _store.SetPermissionIds(id, permissionIds);
            return Task.FromResult(id);
        }

        public Task UpdateAsync(UserEntity user, CancellationToken cancellationToken = default)
        {
            _store.UpdateUser(user);
            return Task.CompletedTask;
        }

        public Task UpdateWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            _store.UpdateUser(user);
            _store.SetPermissionIds(user.Id, permissionIds);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(long id, CancellationToken cancellationToken = default)
        {
            _store.DeleteUser(id);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<int>> GetPermissionIdsAsync(long userId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_store.GetPermissionIds(userId));
        }

        public Task SetPermissionIdsAsync(long userId, IReadOnlyCollection<int> permissionIds, CancellationToken cancellationToken = default)
        {
            _store.SetPermissionIds(userId, permissionIds);
            return Task.CompletedTask;
        }
    }
}

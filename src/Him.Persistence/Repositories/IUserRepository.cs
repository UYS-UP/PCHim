using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Persistence.Repositories
{
    public interface IUserRepository
    {
        Task<IReadOnlyList<UserEntity>> GetAllAsync(CancellationToken cancellationToken = default);

        Task<UserEntity?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

        Task<UserEntity?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);

        Task<long> AddAsync(UserEntity user, CancellationToken cancellationToken = default);

        Task<long> AddWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default);

        Task UpdateAsync(UserEntity user, CancellationToken cancellationToken = default);

        Task UpdateWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default);

        Task DeleteAsync(long id, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<int>> GetPermissionIdsAsync(long userId, CancellationToken cancellationToken = default);

        Task SetPermissionIdsAsync(long userId, IReadOnlyCollection<int> permissionIds, CancellationToken cancellationToken = default);
    }
}

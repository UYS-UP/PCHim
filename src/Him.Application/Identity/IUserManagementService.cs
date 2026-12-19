using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Entities;

namespace Him.Application.Identity
{
    public interface IUserManagementService
    {
        Task<IReadOnlyList<UserDetails>> GetUsersAsync(CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PermissionEntity>> GetPermissionsAsync(CancellationToken cancellationToken = default);

        Task<OperationResult> CreateUserAsync(
            string username,
            string password,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default);

        Task<OperationResult> UpdateUserAsync(
            long userId,
            string username,
            string? newPassword,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default);

        Task<OperationResult> DeleteUserAsync(long userId, CancellationToken cancellationToken = default);
    }
}

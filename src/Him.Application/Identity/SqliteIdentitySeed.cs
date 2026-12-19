using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Application.Security;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Application.Identity
{
    public sealed class SqliteIdentitySeed
    {
        private readonly IUserRepository _userRepository;
        private readonly IPermissionRepository _permissionRepository;
        private readonly IPasswordHasher _passwordHasher;
        private readonly TimeProvider _timeProvider;

        public SqliteIdentitySeed(
            IUserRepository userRepository,
            IPermissionRepository permissionRepository,
            IPasswordHasher passwordHasher,
            TimeProvider? timeProvider = null)
        {
            _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
            _permissionRepository = permissionRepository ?? throw new ArgumentNullException(nameof(permissionRepository));
            _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task EnsureSeededAsync(CancellationToken cancellationToken = default)
        {
            var existing = await _userRepository.GetByUsernameAsync(IdentitySeed.ADMIN_USERNAME, cancellationToken)
                .ConfigureAwait(false);
            if (existing != null)
            {
                return;
            }

            var permissions = await _permissionRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            if (permissions.Count == 0)
            {
                throw new InvalidOperationException("权限字典为空，无法初始化默认管理员。");
            }

            var permissionIds = new List<int>(permissions.Count);
            foreach (var permission in permissions)
            {
                permissionIds.Add(permission.Id);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var admin = new UserEntity
            {
                Username = IdentitySeed.ADMIN_USERNAME,
                PasswordHash = _passwordHasher.HashPassword(IdentitySeed.ADMIN_PASSWORD),
                Status = UserStatus.Offline,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            try
            {
                await _userRepository.AddWithPermissionsAsync(admin, permissionIds, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                var raced = await _userRepository.GetByUsernameAsync(IdentitySeed.ADMIN_USERNAME, cancellationToken)
                    .ConfigureAwait(false);
                if (raced == null)
                {
                    throw;
                }
            }
        }
    }
}

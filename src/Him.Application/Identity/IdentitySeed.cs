using System;
using System.Collections.Generic;
using Him.Application.Security;
using Him.Persistence.Entities;
using Him.Persistence.InMemory;

namespace Him.Application.Identity
{
    public static class IdentitySeed
    {
        public const string ADMIN_USERNAME = "admin";
        public const string ADMIN_PASSWORD = "123456";

        public static InMemoryIdentityStore CreateDefaultStore(IPasswordHasher passwordHasher, TimeProvider timeProvider)
        {
            if (passwordHasher == null)
            {
                throw new ArgumentNullException(nameof(passwordHasher));
            }

            timeProvider ??= TimeProvider.System;
            var permissions = PermissionCodes.CreateDefaultPermissions();
            var permissionIds = new List<int>(permissions.Count);
            foreach (var permission in permissions)
            {
                permissionIds.Add(permission.Id);
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var admin = new UserEntity
            {
                Id = 1,
                Username = ADMIN_USERNAME,
                PasswordHash = passwordHasher.HashPassword(ADMIN_PASSWORD),
                Status = UserStatus.Offline,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            return new InMemoryIdentityStore(permissions, admin, permissionIds);
        }
    }
}

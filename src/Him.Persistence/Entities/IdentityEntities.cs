using System;

namespace Him.Persistence.Entities
{
    public enum UserStatus : byte
    {
        Offline = 0,
        Online = 1
    }

    public sealed class UserEntity
    {
        public long Id { get; set; }

        public string Username { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;

        public DateTime? LastLoginAtUtc { get; set; }

        public UserStatus Status { get; set; } = UserStatus.Offline;

        public DateTime CreatedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }
    }

    public sealed class PermissionEntity
    {
        public int Id { get; set; }

        public string Code { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Module { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public int SortOrder { get; set; }
    }

    public sealed class UserPermissionEntity
    {
        public long UserId { get; set; }

        public int PermissionId { get; set; }
    }
}

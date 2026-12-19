using System;

namespace Him.Persistence.Entities
{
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
}

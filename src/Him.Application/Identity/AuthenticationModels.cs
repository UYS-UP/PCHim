using System;
using System.Collections.Generic;
using Him.Persistence.Entities;

namespace Him.Application.Identity
{
    public interface IUserSession
    {
        UserEntity? CurrentUser { get; }

        bool IsAuthenticated { get; }

        event Action? CurrentUserChanged;

        bool HasPermission(string permissionCode);
    }

    public sealed class UserSession : IUserSession
    {
        private readonly object _sync = new object();
        private UserEntity? _currentUser;
        private HashSet<string> _permissions = new HashSet<string>(StringComparer.Ordinal);

        public UserEntity? CurrentUser
        {
            get
            {
                lock (_sync)
                {
                    return _currentUser == null ? null : Clone(_currentUser);
                }
            }
        }

        public bool IsAuthenticated
        {
            get
            {
                lock (_sync)
                {
                    return _currentUser != null;
                }
            }
        }

        public event Action? CurrentUserChanged;

        public bool HasPermission(string permissionCode)
        {
            if (string.IsNullOrWhiteSpace(permissionCode))
            {
                return false;
            }

            lock (_sync)
            {
                return _permissions.Contains(permissionCode);
            }
        }

        internal void SetSession(UserEntity user, IReadOnlyCollection<string> permissionCodes)
        {
            lock (_sync)
            {
                _currentUser = Clone(user);
                _permissions = new HashSet<string>(permissionCodes, StringComparer.Ordinal);
            }

            CurrentUserChanged?.Invoke();
        }

        internal void Clear()
        {
            lock (_sync)
            {
                _currentUser = null;
                _permissions = new HashSet<string>(StringComparer.Ordinal);
            }

            CurrentUserChanged?.Invoke();
        }

        private static UserEntity Clone(UserEntity source)
        {
            return new UserEntity
            {
                Id = source.Id,
                Username = source.Username,
                PasswordHash = source.PasswordHash,
                LastLoginAtUtc = source.LastLoginAtUtc,
                Status = source.Status,
                CreatedAtUtc = source.CreatedAtUtc,
                UpdatedAtUtc = source.UpdatedAtUtc
            };
        }
    }
}

using System;
using System.Collections.Generic;
using Him.Persistence.Entities;

namespace Him.Persistence.InMemory
{
    public sealed class InMemoryIdentityStore
    {
        private readonly object _sync = new object();
        private readonly Dictionary<long, UserEntity> _users = new Dictionary<long, UserEntity>();
        private readonly Dictionary<int, PermissionEntity> _permissions = new Dictionary<int, PermissionEntity>();
        private readonly Dictionary<long, HashSet<int>> _userPermissions = new Dictionary<long, HashSet<int>>();
        private long _nextUserId = 1;

        public InMemoryIdentityStore(
            IEnumerable<PermissionEntity> permissions,
            UserEntity? adminUser = null,
            IEnumerable<int>? adminPermissionIds = null)
        {
            if (permissions == null)
            {
                throw new ArgumentNullException(nameof(permissions));
            }

            foreach (var permission in permissions)
            {
                _permissions[permission.Id] = Clone(permission);
            }

            if (adminUser != null)
            {
                var id = adminUser.Id > 0 ? adminUser.Id : _nextUserId;
                var admin = Clone(adminUser);
                admin.Id = id;
                _users[id] = admin;
                _userPermissions[id] = new HashSet<int>(adminPermissionIds ?? Array.Empty<int>());
                if (id >= _nextUserId)
                {
                    _nextUserId = id + 1;
                }
            }
        }

        public IReadOnlyList<UserEntity> GetAllUsers()
        {
            lock (_sync)
            {
                var list = new List<UserEntity>(_users.Count);
                foreach (var user in _users.Values)
                {
                    list.Add(Clone(user));
                }

                return list;
            }
        }

        public UserEntity? GetUserById(long id)
        {
            lock (_sync)
            {
                return _users.TryGetValue(id, out var user) ? Clone(user) : null;
            }
        }

        public UserEntity? GetUserByUsername(string username)
        {
            lock (_sync)
            {
                foreach (var user in _users.Values)
                {
                    if (string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase))
                    {
                        return Clone(user);
                    }
                }

                return null;
            }
        }

        public long AddUser(UserEntity user)
        {
            lock (_sync)
            {
                EnsureUniqueUsernameLocked(user.Username, 0);
                var id = _nextUserId++;
                var copy = Clone(user);
                copy.Id = id;
                _users[id] = copy;
                _userPermissions[id] = new HashSet<int>();
                return id;
            }
        }

        public void UpdateUser(UserEntity user)
        {
            lock (_sync)
            {
                if (!_users.ContainsKey(user.Id))
                {
                    throw new InvalidOperationException($"用户 Id={user.Id} 不存在。");
                }

                EnsureUniqueUsernameLocked(user.Username, user.Id);
                _users[user.Id] = Clone(user);
            }
        }

        public void DeleteUser(long id)
        {
            lock (_sync)
            {
                _users.Remove(id);
                _userPermissions.Remove(id);
            }
        }

        public IReadOnlyList<int> GetPermissionIds(long userId)
        {
            lock (_sync)
            {
                return _userPermissions.TryGetValue(userId, out var set)
                    ? new List<int>(set)
                    : new List<int>();
            }
        }

        public void SetPermissionIds(long userId, IEnumerable<int> permissionIds)
        {
            lock (_sync)
            {
                if (!_users.ContainsKey(userId))
                {
                    throw new InvalidOperationException($"用户 Id={userId} 不存在。");
                }

                var set = new HashSet<int>();
                foreach (var permissionId in permissionIds)
                {
                    if (_permissions.ContainsKey(permissionId))
                    {
                        set.Add(permissionId);
                    }
                }

                _userPermissions[userId] = set;
            }
        }

        public IReadOnlyList<PermissionEntity> GetAllPermissions()
        {
            lock (_sync)
            {
                var list = new List<PermissionEntity>(_permissions.Values);
                list.Sort((a, b) => a.SortOrder.CompareTo(b.SortOrder));
                var result = new List<PermissionEntity>(list.Count);
                foreach (var permission in list)
                {
                    result.Add(Clone(permission));
                }

                return result;
            }
        }

        public bool ContainsPermission(int permissionId)
        {
            lock (_sync)
            {
                return _permissions.ContainsKey(permissionId);
            }
        }

        private void EnsureUniqueUsernameLocked(string username, long currentUserId)
        {
            foreach (var user in _users.Values)
            {
                if (user.Id != currentUserId &&
                    string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"用户名 {username} 已存在。");
                }
            }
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

        private static PermissionEntity Clone(PermissionEntity source)
        {
            return new PermissionEntity
            {
                Id = source.Id,
                Code = source.Code,
                Name = source.Name,
                Module = source.Module,
                Description = source.Description,
                SortOrder = source.SortOrder
            };
        }
    }
}

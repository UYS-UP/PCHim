using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Application.Identity;
using Him.Application.Security;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Application.Identity
{
    public readonly struct OperationResult
    {
        private OperationResult(bool isSuccess, string errorMessage)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage;
        }

        public bool IsSuccess { get; }

        public string ErrorMessage { get; }

        public static OperationResult Ok()
        {
            return new OperationResult(true, string.Empty);
        }

        public static OperationResult Fail(string errorMessage)
        {
            return new OperationResult(false, errorMessage);
        }
    }

    public sealed class UserDetails
    {
        public UserDetails(UserEntity user, IReadOnlyList<int> permissionIds)
        {
            User = user;
            PermissionIds = permissionIds;
        }

        public UserEntity User { get; }

        public IReadOnlyList<int> PermissionIds { get; }
    }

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

    public sealed class UserManagementService : IUserManagementService
    {
        private const int MIN_PASSWORD_LENGTH = 6;

        private readonly IUserRepository _userRepository;
        private readonly IPermissionRepository _permissionRepository;
        private readonly IPasswordHasher _passwordHasher;
        private readonly UserSession _session;
        private readonly TimeProvider _timeProvider;

        public UserManagementService(
            IUserRepository userRepository,
            IPermissionRepository permissionRepository,
            IPasswordHasher passwordHasher,
            UserSession session,
            TimeProvider? timeProvider = null)
        {
            _userRepository = userRepository;
            _permissionRepository = permissionRepository;
            _passwordHasher = passwordHasher;
            _session = session;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task<IReadOnlyList<UserDetails>> GetUsersAsync(CancellationToken cancellationToken = default)
        {
            var users = await _userRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<UserDetails>(users.Count);
            foreach (var user in users)
            {
                var permissionIds = await _userRepository.GetPermissionIdsAsync(user.Id, cancellationToken)
                    .ConfigureAwait(false);
                list.Add(new UserDetails(user, permissionIds));
            }

            list.Sort((a, b) => a.User.Id.CompareTo(b.User.Id));
            return list;
        }

        public Task<IReadOnlyList<PermissionEntity>> GetPermissionsAsync(CancellationToken cancellationToken = default)
        {
            return _permissionRepository.GetAllAsync(cancellationToken);
        }

        public async Task<OperationResult> CreateUserAsync(
            string username,
            string password,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            if (!_session.HasPermission(PermissionCodes.UsersManage))
            {
                return OperationResult.Fail("权限不足，无法管理用户。");
            }

            var name = username?.Trim() ?? string.Empty;
            var validation = ValidateUsername(name);
            if (!validation.IsSuccess)
            {
                return validation;
            }

            if (string.IsNullOrEmpty(password) || password.Length < MIN_PASSWORD_LENGTH)
            {
                return OperationResult.Fail($"密码长度不能少于 {MIN_PASSWORD_LENGTH} 位。");
            }

            var permissionsResult = await ValidatePermissionsAsync(permissionIds, cancellationToken).ConfigureAwait(false);
            if (!permissionsResult.IsSuccess)
            {
                return permissionsResult;
            }

            if (await _userRepository.GetByUsernameAsync(name, cancellationToken).ConfigureAwait(false) != null)
            {
                return OperationResult.Fail($"用户名 {name} 已存在。");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var user = new UserEntity
            {
                Username = name,
                PasswordHash = _passwordHasher.HashPassword(password),
                Status = UserStatus.Offline,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            try
            {
                var id = await _userRepository.AddAsync(user, cancellationToken).ConfigureAwait(false);
                await _userRepository.SetPermissionIdsAsync(id, permissionIds, cancellationToken).ConfigureAwait(false);
                return OperationResult.Ok();
            }
            catch (InvalidOperationException ex)
            {
                return OperationResult.Fail(ex.Message);
            }
        }

        public async Task<OperationResult> UpdateUserAsync(
            long userId,
            string username,
            string? newPassword,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            if (!_session.HasPermission(PermissionCodes.UsersManage))
            {
                return OperationResult.Fail("权限不足，无法管理用户。");
            }

            var user = await _userRepository.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (user == null)
            {
                return OperationResult.Fail("用户不存在。");
            }

            var name = username?.Trim() ?? string.Empty;
            var isBuiltInAdmin = string.Equals(user.Username, IdentitySeed.ADMIN_USERNAME, StringComparison.Ordinal);
            if (isBuiltInAdmin && !string.Equals(name, IdentitySeed.ADMIN_USERNAME, StringComparison.Ordinal))
            {
                return OperationResult.Fail("内置管理员用户名不可修改。");
            }

            var validation = ValidateUsername(name);
            if (!validation.IsSuccess)
            {
                return validation;
            }

            if (!string.IsNullOrEmpty(newPassword) && newPassword.Length < MIN_PASSWORD_LENGTH)
            {
                return OperationResult.Fail($"密码长度不能少于 {MIN_PASSWORD_LENGTH} 位。");
            }

            var permissionsResult = await ValidatePermissionsAsync(permissionIds, cancellationToken).ConfigureAwait(false);
            if (!permissionsResult.IsSuccess)
            {
                return permissionsResult;
            }

            var existing = await _userRepository.GetByUsernameAsync(name, cancellationToken).ConfigureAwait(false);
            if (existing != null && existing.Id != userId)
            {
                return OperationResult.Fail($"用户名 {name} 已存在。");
            }

            var effectivePermissionIds = permissionIds;
            if (isBuiltInAdmin)
            {
                var all = await _permissionRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
                var allIds = new List<int>(all.Count);
                foreach (var permission in all)
                {
                    allIds.Add(permission.Id);
                }

                effectivePermissionIds = allIds;
            }

            user.Username = name;
            user.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (!string.IsNullOrEmpty(newPassword))
            {
                user.PasswordHash = _passwordHasher.HashPassword(newPassword);
            }

            try
            {
                await _userRepository.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
                await _userRepository.SetPermissionIdsAsync(userId, effectivePermissionIds, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return OperationResult.Fail(ex.Message);
            }

            if (_session.CurrentUser != null && _session.CurrentUser.Id == userId)
            {
                var codes = await LoadPermissionCodesAsync(effectivePermissionIds, cancellationToken).ConfigureAwait(false);
                _session.SetSession(user, codes);
            }

            return OperationResult.Ok();
        }

        public async Task<OperationResult> DeleteUserAsync(long userId, CancellationToken cancellationToken = default)
        {
            if (!_session.HasPermission(PermissionCodes.UsersManage))
            {
                return OperationResult.Fail("权限不足，无法管理用户。");
            }

            var user = await _userRepository.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (user == null)
            {
                return OperationResult.Fail("用户不存在。");
            }

            if (string.Equals(user.Username, IdentitySeed.ADMIN_USERNAME, StringComparison.OrdinalIgnoreCase))
            {
                return OperationResult.Fail("内置管理员不可删除。");
            }

            var current = _session.CurrentUser;
            if (current != null && current.Id == userId)
            {
                return OperationResult.Fail("不能删除当前登录用户。");
            }

            await _userRepository.DeleteAsync(userId, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }

        private static OperationResult ValidateUsername(string username)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                return OperationResult.Fail("用户名不能为空。");
            }

            if (username.Length > 50)
            {
                return OperationResult.Fail("用户名长度不能超过 50 个字符。");
            }

            return OperationResult.Ok();
        }

        private async Task<OperationResult> ValidatePermissionsAsync(
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken)
        {
            if (permissionIds == null || permissionIds.Count == 0)
            {
                return OperationResult.Ok();
            }

            var all = await _permissionRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var valid = new HashSet<int>();
            foreach (var permission in all)
            {
                valid.Add(permission.Id);
            }

            foreach (var permissionId in permissionIds)
            {
                if (!valid.Contains(permissionId))
                {
                    return OperationResult.Fail($"权限 Id={permissionId} 不存在。");
                }
            }

            return OperationResult.Ok();
        }

        private async Task<IReadOnlyCollection<string>> LoadPermissionCodesAsync(
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken)
        {
            var all = await _permissionRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var byId = new Dictionary<int, string>();
            foreach (var permission in all)
            {
                byId[permission.Id] = permission.Code;
            }

            var codes = new List<string>();
            foreach (var permissionId in permissionIds)
            {
                if (byId.TryGetValue(permissionId, out var code))
                {
                    codes.Add(code);
                }
            }

            return codes;
        }
    }
}

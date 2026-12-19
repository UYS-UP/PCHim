using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Him.Application.Auditing;
using Him.Application.Security;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Application.Identity
{
    public sealed class AuthService : IAuthService
    {
        private readonly IUserRepository _userRepository;
        private readonly IPermissionRepository _permissionRepository;
        private readonly IPasswordHasher _passwordHasher;
        private readonly UserSession _session;
        private readonly TimeProvider _timeProvider;
        private readonly IOperationLogService? _operationLog;

        public AuthService(
            IUserRepository userRepository,
            IPermissionRepository permissionRepository,
            IPasswordHasher passwordHasher,
            UserSession session,
            TimeProvider? timeProvider = null,
            IOperationLogService? operationLog = null)
        {
            _userRepository = userRepository;
            _permissionRepository = permissionRepository;
            _passwordHasher = passwordHasher;
            _session = session;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _operationLog = operationLog;
        }

        public async Task<AuthResult> LoginAsync(
            string username,
            string password,
            CancellationToken cancellationToken = default)
        {
            var name = username?.Trim();
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(password))
            {
                _operationLog?.Log(null, name ?? string.Empty, "Auth", "Login", name ?? string.Empty, false, "用户名或密码为空。");
                return AuthResult.Failure("请输入用户名和密码。");
            }

            var user = await _userRepository.GetByUsernameAsync(name, cancellationToken).ConfigureAwait(false);
            if (user == null || !_passwordHasher.VerifyPassword(password, user.PasswordHash))
            {
                _operationLog?.Log(user?.Id, name, "Auth", "Login", name, false, "用户名或密码错误。");
                return AuthResult.Failure("用户名或密码错误。");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            user.Status = UserStatus.Online;
            user.LastLoginAtUtc = now;
            user.UpdatedAtUtc = now;
            await _userRepository.UpdateAsync(user, cancellationToken).ConfigureAwait(false);

            var permissionCodes = await GetPermissionCodesAsync(user.Id, cancellationToken).ConfigureAwait(false);
            _session.SetSession(user, permissionCodes);
            _operationLog?.Log(user.Id, user.Username, "Auth", "Login", user.Username, true);
            return AuthResult.Success(user);
        }

        public async Task LogoutAsync(CancellationToken cancellationToken = default)
        {
            var current = _session.CurrentUser;
            if (current == null)
            {
                return;
            }

            var stored = await _userRepository.GetByIdAsync(current.Id, cancellationToken).ConfigureAwait(false);
            if (stored != null)
            {
                stored.Status = UserStatus.Offline;
                stored.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
                await _userRepository.UpdateAsync(stored, cancellationToken).ConfigureAwait(false);
            }

            _session.Clear();
            _operationLog?.Log(current.Id, current.Username, "Auth", "Logout", current.Username, true);
        }

        internal async Task<IReadOnlyCollection<string>> GetPermissionCodesAsync(
            long userId,
            CancellationToken cancellationToken)
        {
            var permissionIds = await _userRepository.GetPermissionIdsAsync(userId, cancellationToken).ConfigureAwait(false);
            if (permissionIds.Count == 0)
            {
                return Array.Empty<string>();
            }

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

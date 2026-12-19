using Him.Persistence.Entities;

namespace Him.Application.Permissions
{
    public interface IPermissionService
    {
        bool HasPermission(string permissionCode);

        bool IsAuthenticated { get; }

        UserEntity? CurrentUser { get; }
    }

    public sealed class PermissionService : IPermissionService
    {
        private readonly Identity.IUserSession _session;

        public PermissionService(Identity.IUserSession session)
        {
            _session = session;
        }

        public bool HasPermission(string permissionCode)
        {
            return _session.HasPermission(permissionCode);
        }

        public bool IsAuthenticated => _session.IsAuthenticated;

        public UserEntity? CurrentUser => _session.CurrentUser;
    }
}

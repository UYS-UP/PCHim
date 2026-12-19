using Him.Persistence.Entities;

namespace Him.Application.Permissions
{
    public interface IPermissionService
    {
        bool HasPermission(string permissionCode);

        bool IsAuthenticated { get; }

        UserEntity? CurrentUser { get; }
    }
}

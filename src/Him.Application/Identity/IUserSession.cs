using System;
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
}

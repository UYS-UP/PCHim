using System.Collections.Generic;
using Him.Persistence.Entities;

namespace Him.Application.Identity
{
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
}

using Him.Application.Identity;
using Him.Persistence.Entities;

namespace Him.Desktop.ViewModels
{
    public sealed class UserItemViewModel
    {
        public UserItemViewModel(UserDetails details)
        {
            Details = details;
        }

        public UserDetails Details { get; }

        public long Id => Details.User.Id;

        public string Username => Details.User.Username;

        public string StatusText => Details.User.Status == UserStatus.Online ? "在线" : "离线";

        public string LastLoginText => Details.User.LastLoginAtUtc.HasValue
            ? Details.User.LastLoginAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "-";
    }
}

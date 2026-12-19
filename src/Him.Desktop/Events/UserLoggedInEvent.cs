using Him.Persistence.Entities;
using Prism.Events;

namespace Him.Desktop.Events
{
    public sealed class UserLoggedInEvent : PubSubEvent<UserEntity>
    {
    }
}

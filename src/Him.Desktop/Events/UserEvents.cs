using Him.Persistence.Entities;
using Prism.Events;

namespace Him.Desktop.Events
{
    public sealed class UserLoggedInEvent : PubSubEvent<UserEntity>
    {
    }
}

namespace Him.Desktop.Regions
{
    public static class RegionNames
    {
        public const string ContentRegion = "ContentRegion";
    }
}

namespace Him.Desktop.Services
{
    public interface IDialogPromptService
    {
        bool Confirm(string title, string message);
    }

    public sealed class DialogPromptService : IDialogPromptService
    {
        public bool Confirm(string title, string message)
        {
            return System.Windows.MessageBox.Show(
                message,
                title,
                System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.OK;
        }
    }
}

using System.Windows;
using Him.Application.Configuration;

namespace Him.Desktop.Services
{
    public sealed class ConfigPromptService : IConfigPromptService
    {
        public bool Confirm(string title, string message)
        {
            return MessageBox.Show(
                message,
                title,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) == MessageBoxResult.OK;
        }

        public void ShowError(string title, string message)
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

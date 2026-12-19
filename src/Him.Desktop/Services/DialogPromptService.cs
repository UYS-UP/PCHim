using System.Windows;

namespace Him.Desktop.Services
{
    public sealed class DialogPromptService : IDialogPromptService
    {
        public bool Confirm(string title, string message)
        {
            return MessageBox.Show(
                message,
                title,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) == MessageBoxResult.OK;
        }
    }
}

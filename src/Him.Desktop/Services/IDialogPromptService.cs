namespace Him.Desktop.Services
{
    public interface IDialogPromptService
    {
        bool Confirm(string title, string message);
    }
}

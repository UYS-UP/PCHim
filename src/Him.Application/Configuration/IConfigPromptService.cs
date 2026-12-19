namespace Him.Application.Configuration
{
    public interface IConfigPromptService
    {
        bool Confirm(string title, string message);

        void ShowError(string title, string message);
    }
}

namespace Him.Application.Configuration
{
    public interface IConfigFileService
    {
        string? OpenJsonFile();

        string? SaveJsonFile(string suggestedFileName);

        string ReadAllText(string path);

        void WriteAllText(string path, string content);
    }
}

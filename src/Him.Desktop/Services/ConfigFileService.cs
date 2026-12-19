using System.IO;
using System.Text;
using Him.Application.Configuration;
using Microsoft.Win32;

namespace Him.Desktop.Services
{
    public sealed class ConfigFileService : IConfigFileService
    {
        public string? OpenJsonFile()
        {
            var dialog = new OpenFileDialog
            {
                Title = "加载配置文件",
                Filter = "JSON 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                DefaultExt = ".json",
                CheckFileExists = true,
                Multiselect = false
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? SaveJsonFile(string suggestedFileName)
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存配置文件",
                Filter = "JSON 配置文件 (*.json)|*.json",
                DefaultExt = ".json",
                FileName = suggestedFileName,
                AddExtension = true,
                OverwritePrompt = true
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string ReadAllText(string path)
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }

        public void WriteAllText(string path, string content)
        {
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }
    }
}

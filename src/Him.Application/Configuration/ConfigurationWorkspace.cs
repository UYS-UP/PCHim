using System;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed class ConfigurationWorkspace
    {
        private readonly object _sync = new object();
        private ProjectJsonConfig? _currentConfig;
        private string? _sourcePath;
        private long _version;

        public ProjectJsonConfig? CurrentConfig
        {
            get
            {
                lock (_sync)
                {
                    return _currentConfig;
                }
            }
        }

        public string? SourcePath
        {
            get
            {
                lock (_sync)
                {
                    return _sourcePath;
                }
            }
        }

        public long Version
        {
            get
            {
                lock (_sync)
                {
                    return _version;
                }
            }
        }

        public void SetConfig(ProjectJsonConfig? config, string? sourcePath)
        {
            lock (_sync)
            {
                _currentConfig = config;
                _sourcePath = string.IsNullOrWhiteSpace(sourcePath) ? null : sourcePath;
                _version++;
            }
        }
    }
}

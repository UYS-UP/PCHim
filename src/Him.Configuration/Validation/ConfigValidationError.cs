namespace Him.Configuration.Validation
{
    public readonly struct ConfigValidationError
    {
        public ConfigValidationError(string path, string message)
        {
            Path = path;
            Message = message;
        }

        public string Path { get; }

        public string Message { get; }

        public override string ToString()
        {
            return $"{Path}: {Message}";
        }
    }
}

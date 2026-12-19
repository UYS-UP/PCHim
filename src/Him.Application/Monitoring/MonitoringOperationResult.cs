namespace Him.Application.Monitoring
{
    public readonly struct MonitoringOperationResult
    {
        private MonitoringOperationResult(bool isSuccess, string errorMessage)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage;
        }

        public bool IsSuccess { get; }

        public string ErrorMessage { get; }

        public static MonitoringOperationResult Ok()
        {
            return new MonitoringOperationResult(true, string.Empty);
        }

        public static MonitoringOperationResult Fail(string errorMessage)
        {
            return new MonitoringOperationResult(false, errorMessage);
        }
    }
}

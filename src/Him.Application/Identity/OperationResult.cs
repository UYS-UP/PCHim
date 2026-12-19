namespace Him.Application.Identity
{
    public readonly struct OperationResult
    {
        private OperationResult(bool isSuccess, string errorMessage)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage;
        }

        public bool IsSuccess { get; }

        public string ErrorMessage { get; }

        public static OperationResult Ok()
        {
            return new OperationResult(true, string.Empty);
        }

        public static OperationResult Fail(string errorMessage)
        {
            return new OperationResult(false, errorMessage);
        }
    }
}

namespace Him.Connections
{
    public enum ConnectionState : byte
    {
        Disconnected = 0,
        Connecting = 1,
        Connected = 2,
        Disconnecting = 3,
        Faulted = 4,
        Reconnecting = 5
    }

    public enum ConnectionFailureKind : byte
    {
        None = 0,
        NotConnected,
        Reconnecting,
        ConnectFailed,
        HandshakeFailed,
        HandshakeTimeout,
        Disconnected,
        Cancelled,
        Busy,
        ExpiredBeforeSend
    }

    public readonly struct ConnectionOperationResult
    {
        private ConnectionOperationResult(bool isSuccess, ConnectionFailureKind failureKind, int detailCode, string message)
        {
            IsSuccess = isSuccess;
            FailureKind = failureKind;
            DetailCode = detailCode;
            Message = message;
        }

        private ConnectionOperationResult(bool isSuccess, bool _)
        {
            IsSuccess = isSuccess;
            FailureKind = ConnectionFailureKind.None;
            DetailCode = 0;
            Message = string.Empty;
        }

        public bool IsSuccess { get; }

        public ConnectionFailureKind FailureKind { get; }

        public int DetailCode { get; }

        public string Message { get; }

        public static ConnectionOperationResult Ok()
        {
            return new ConnectionOperationResult(true, true);
        }

        public static ConnectionOperationResult Fail(ConnectionFailureKind failureKind, string message, int detailCode = 0)
        {
            return new ConnectionOperationResult(false, failureKind, detailCode, message);
        }
    }

    public readonly struct ConnectionOpenOutcome
    {
        private ConnectionOpenOutcome(bool isSuccess, ConnectionFailureKind failureKind, int detailCode, string message)
        {
            IsSuccess = isSuccess;
            FailureKind = failureKind;
            DetailCode = detailCode;
            Message = message;
        }

        public bool IsSuccess { get; }

        public ConnectionFailureKind FailureKind { get; }

        public int DetailCode { get; }

        public string Message { get; }

        public static ConnectionOpenOutcome Ok()
        {
            return new ConnectionOpenOutcome(true, ConnectionFailureKind.None, 0, string.Empty);
        }

        public static ConnectionOpenOutcome Fail(
            ConnectionFailureKind failureKind,
            string message,
            int detailCode = 0)
        {
            return new ConnectionOpenOutcome(false, failureKind, detailCode, message);
        }
    }

    public readonly struct ExchangeOutcome<TResponse>
    {
        private ExchangeOutcome(TResponse response, bool fatal, string? faultMessage)
        {
            Response = response;
            Fatal = fatal;
            FaultMessage = faultMessage;
        }

        public TResponse Response { get; }

        public bool Fatal { get; }

        public string? FaultMessage { get; }

        public static ExchangeOutcome<TResponse> Completed(TResponse response)
        {
            return new ExchangeOutcome<TResponse>(response, false, null);
        }

        public static ExchangeOutcome<TResponse> FatalFailure(TResponse response, string faultMessage)
        {
            return new ExchangeOutcome<TResponse>(response, true, faultMessage);
        }
    }
}

using System.Collections.Generic;

namespace Him.S7.Runtime
{
    public sealed class S7TransactionRequest
    {
        internal S7TransactionRequest(
            S7DeviceRuntime device,
            IReadOnlyList<S7ReadItem>? readItems,
            IReadOnlyList<S7WriteItem>? writeItems)
        {
            Device = device;
            ReadItems = readItems;
            WriteItems = writeItems;
        }

        internal S7DeviceRuntime Device { get; }

        internal IReadOnlyList<S7ReadItem>? ReadItems { get; }

        internal IReadOnlyList<S7WriteItem>? WriteItems { get; }

        internal bool IsWrite => WriteItems != null;
    }

    public sealed class S7ExchangeResult
    {
        private S7ExchangeResult(bool isSuccess, S7Error error, IReadOnlyList<S7ItemResult> items)
        {
            IsSuccess = isSuccess;
            Error = error;
            Items = items;
        }

        public bool IsSuccess { get; }

        public S7Error Error { get; }

        public IReadOnlyList<S7ItemResult> Items { get; }

        public static S7ExchangeResult Ok(IReadOnlyList<S7ItemResult> items)
        {
            return new S7ExchangeResult(true, default, items);
        }

        public static S7ExchangeResult Fail(S7Error error)
        {
            return new S7ExchangeResult(false, error, System.Array.Empty<S7ItemResult>());
        }
    }
}

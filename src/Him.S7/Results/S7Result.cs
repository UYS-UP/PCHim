using System;

namespace Him.S7
{
    public readonly struct S7Result
    {
        private S7Result(bool isSuccess, S7Error error)
        {
            IsSuccess = isSuccess;
            Error = error;
        }

        public bool IsSuccess { get; }

        public S7Error Error { get; }

        public static S7Result Ok()
        {
            return new S7Result(true, default);
        }

        public static S7Result Fail(S7Error error)
        {
            return new S7Result(false, error);
        }
    }

    public readonly struct S7Result<T>
    {
        private readonly T _value;

        private S7Result(bool isSuccess, T value, S7Error error)
        {
            IsSuccess = isSuccess;
            _value = value;
            Error = error;
        }

        public bool IsSuccess { get; }

        public S7Error Error { get; }

        public T Value => IsSuccess ? _value : throw new InvalidOperationException("请求失败时不能读取 Value。");

        public static S7Result<T> Ok(T value)
        {
            return new S7Result<T>(true, value, default);
        }

        public static S7Result<T> Fail(S7Error error)
        {
            return new S7Result<T>(false, default!, error);
        }
    }

    public sealed class S7ItemResult
    {
        public S7ItemResult(int index, bool isSuccess, byte[] data, S7Error error)
        {
            Index = index;
            IsSuccess = isSuccess;
            Data = data;
            Error = error;
        }

        public int Index { get; }

        public bool IsSuccess { get; }

        public byte[] Data { get; }

        public S7Error Error { get; }

        public static S7ItemResult Success(int index, byte[] data)
        {
            return new S7ItemResult(index, true, data, default);
        }

        public static S7ItemResult Fail(int index, S7Error error)
        {
            return new S7ItemResult(index, false, Array.Empty<byte>(), error);
        }
    }
}

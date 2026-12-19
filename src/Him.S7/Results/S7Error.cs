using System;

namespace Him.S7
{
    public readonly struct S7Error
    {
        private readonly string? _message;

        private S7Error(
            S7ErrorCategory category,
            byte detailCode,
            S7HeaderErrorClass headerErrorClass,
            byte headerErrorCode,
            S7ItemReturnCode itemReturnCode,
            string message)
        {
            Category = category;
            DetailCode = detailCode;
            HeaderErrorClass = headerErrorClass;
            HeaderErrorCode = headerErrorCode;
            ItemReturnCode = itemReturnCode;
            _message = message;
        }

        public S7ErrorCategory Category { get; }

        public byte DetailCode { get; }

        public S7HeaderErrorClass HeaderErrorClass { get; }

        public byte HeaderErrorCode { get; }

        public S7ItemReturnCode ItemReturnCode { get; }

        public string Message => _message ?? string.Empty;

        public bool HasError => Category != S7ErrorCategory.None;

        public S7ConnectionError ConnectionError => (S7ConnectionError)DetailCode;

        public S7RequestError RequestError => (S7RequestError)DetailCode;

        public S7VerificationError VerificationError => (S7VerificationError)DetailCode;

        public static S7Error Connection(S7ConnectionError code, string message)
        {
            return new S7Error(S7ErrorCategory.Connection, (byte)code, S7HeaderErrorClass.None, 0, S7ItemReturnCode.Unknown, message);
        }

        public static S7Error DeviceHeader(S7HeaderErrorClass errorClass, byte errorCode, string message)
        {
            return new S7Error(S7ErrorCategory.Device, 0, errorClass, errorCode, S7ItemReturnCode.Unknown, message);
        }

        public static S7Error DeviceItem(S7ItemReturnCode returnCode, string message)
        {
            return new S7Error(S7ErrorCategory.Device, 0, S7HeaderErrorClass.None, 0, returnCode, message);
        }

        public static S7Error Request(S7RequestError code, string message)
        {
            return new S7Error(S7ErrorCategory.Request, (byte)code, S7HeaderErrorClass.None, 0, S7ItemReturnCode.Unknown, message);
        }

        public static S7Error Cancelled(string message)
        {
            return new S7Error(S7ErrorCategory.Cancelled, 0, S7HeaderErrorClass.None, 0, S7ItemReturnCode.Unknown, message);
        }

        public static S7Error Busy(string message)
        {
            return new S7Error(S7ErrorCategory.Busy, 0, S7HeaderErrorClass.None, 0, S7ItemReturnCode.Unknown, message);
        }

        public static S7Error Verification(S7VerificationError code, string message)
        {
            return new S7Error(S7ErrorCategory.Verification, (byte)code, S7HeaderErrorClass.None, 0, S7ItemReturnCode.Unknown, message);
        }

        public override string ToString()
        {
            if (Category == S7ErrorCategory.Device && HeaderErrorClass != S7HeaderErrorClass.None)
            {
                return $"{Category}({HeaderErrorClass},0x{HeaderErrorCode:X2}): {Message}";
            }

            if (Category == S7ErrorCategory.Device && ItemReturnCode != S7ItemReturnCode.Unknown)
            {
                return $"{Category}(0x{(byte)ItemReturnCode:X2}): {Message}";
            }

            return $"{Category}({DetailCode}): {Message}";
        }
    }
}

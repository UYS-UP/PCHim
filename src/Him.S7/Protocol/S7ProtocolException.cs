using System;

namespace Him.S7.Protocol
{
    internal sealed class S7ProtocolException : Exception
    {
        public S7ProtocolException(S7Error error, bool fatal)
            : base(error.Message)
        {
            Error = error;
            Fatal = fatal;
        }

        public S7Error Error { get; }

        public bool Fatal { get; }
    }
}

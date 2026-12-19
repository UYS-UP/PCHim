using System;
using System.Threading;
using System.Threading.Tasks;
using Him.Connections.Transport;
using Him.Core.Buffers;

namespace Him.S7.Protocol
{
    internal static class TpktCodec
    {
        public const byte VERSION = 3;
        public const int HEADER_LENGTH = 4;
        public const int MAX_LENGTH = 65535;

        public static byte[] Build(byte[] payload)
        {
            var buffer = new ByteBuffer(HEADER_LENGTH + payload.Length);
            buffer.WriteByte(VERSION);
            buffer.WriteByte(0);
            buffer.WriteUInt16BigEndian((ushort)(HEADER_LENGTH + payload.Length));
            buffer.Write(payload);
            return buffer.ToArray();
        }

        public static async Task<byte[]> ReadAsync(ITransport transport, CancellationToken cancellationToken)
        {
            var header = new byte[HEADER_LENGTH];
            await ReadExactAsync(transport, header, cancellationToken).ConfigureAwait(false);

            if (header[0] != VERSION || header[1] != 0)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "TPKT 头无效。"),
                    true);
            }

            var length = (header[2] << 8) | header[3];
            if (length < HEADER_LENGTH + 3 || length > MAX_LENGTH)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, $"TPKT 长度={length} 无效。"),
                    true);
            }

            var payload = new byte[length - HEADER_LENGTH];
            await ReadExactAsync(transport, payload, cancellationToken).ConfigureAwait(false);
            return payload;
        }

        private static async Task ReadExactAsync(
            ITransport transport,
            byte[] buffer,
            CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await transport.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ReceiveFailed, "连接被对端关闭。"),
                        true);
                }

                offset += read;
            }
        }
    }
}

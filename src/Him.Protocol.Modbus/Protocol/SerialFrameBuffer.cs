using System;

namespace Him.Protocol.Modbus.Protocol
{
    internal sealed class SerialFrameBuffer
    {
        private const int INITIAL_CAPACITY = 512;

        private byte[] _buffer = new byte[INITIAL_CAPACITY];
        private int _length;

        public int Length => _length;

        public ReadOnlySpan<byte> AsSpan()
        {
            return new ReadOnlySpan<byte>(_buffer, 0, _length);
        }

        public void Append(ReadOnlySpan<byte> data)
        {
            if (data.Length == 0)
            {
                return;
            }

            EnsureCapacity(data.Length);
            data.CopyTo(_buffer.AsSpan(_length));
            _length += data.Length;
        }

        public void Consume(int count)
        {
            if (count <= 0)
            {
                return;
            }

            if (count >= _length)
            {
                _length = 0;
                return;
            }

            Buffer.BlockCopy(_buffer, count, _buffer, 0, _length - count);
            _length -= count;
        }

        public void Clear()
        {
            _length = 0;
        }

        private void EnsureCapacity(int additional)
        {
            var required = _length + additional;
            if (required <= _buffer.Length)
            {
                return;
            }

            var newCapacity = _buffer.Length * 2;
            while (newCapacity < required)
            {
                newCapacity *= 2;
            }

            Array.Resize(ref _buffer, newCapacity);
        }
    }
}

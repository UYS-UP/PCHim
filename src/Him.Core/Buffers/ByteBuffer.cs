using System;

namespace Him.Core.Buffers
{
    public sealed class ByteBuffer
    {
        private const int DEFAULT_CAPACITY = 64;

        private byte[] _buffer;
        private int _length;

        public ByteBuffer(int capacity = DEFAULT_CAPACITY)
        {
            _buffer = new byte[capacity > 0 ? capacity : DEFAULT_CAPACITY];
        }

        public int Length => _length;

        public int Capacity => _buffer.Length;

        public void Clear()
        {
            _length = 0;
        }

        public void WriteByte(byte value)
        {
            EnsureCapacity(1);
            _buffer[_length++] = value;
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            if (data.Length == 0)
            {
                return;
            }

            EnsureCapacity(data.Length);
            data.CopyTo(_buffer.AsSpan(_length));
            _length += data.Length;
        }

        public void WriteUInt16BigEndian(ushort value)
        {
            EnsureCapacity(2);
            _buffer[_length++] = (byte)(value >> 8);
            _buffer[_length++] = (byte)value;
        }

        public byte[] ToArray()
        {
            if (_length == 0)
            {
                return Array.Empty<byte>();
            }

            var result = new byte[_length];
            Array.Copy(_buffer, result, _length);
            return result;
        }

        public ReadOnlySpan<byte> AsSpan()
        {
            return new ReadOnlySpan<byte>(_buffer, 0, _length);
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

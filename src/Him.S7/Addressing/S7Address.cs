namespace Him.S7
{
    public enum S7Area : byte
    {
        Inputs = 0x81,
        Outputs = 0x82,
        Merkers = 0x83,
        DataBlock = 0x84
    }

    public enum S7ValueKind : byte
    {
        Byte = 0,
        Bit = 1
    }

    public sealed class S7Address
    {
        public S7Address(S7Area area, int byteOffset, ushort dbNumber = 0, byte bitOffset = 0)
        {
            Area = area;
            DbNumber = dbNumber;
            ByteOffset = byteOffset;
            BitOffset = bitOffset;
        }

        public S7Area Area { get; }

        public ushort DbNumber { get; }

        public int ByteOffset { get; }

        public byte BitOffset { get; }
    }

    public sealed class S7ReadItem
    {
        public S7ReadItem(S7Address address, int length)
        {
            Address = address;
            Length = length;
            Kind = S7ValueKind.Byte;
        }

        private S7ReadItem(S7Address address, S7ValueKind kind)
        {
            Address = address;
            Length = 1;
            Kind = kind;
        }

        public S7Address Address { get; }

        public int Length { get; }

        public S7ValueKind Kind { get; }

        public static S7ReadItem ReadBit(S7Address address)
        {
            return new S7ReadItem(address, S7ValueKind.Bit);
        }
    }

    public sealed class S7WriteItem
    {
        public S7WriteItem(S7Address address, byte[] data)
        {
            Address = address;
            Data = data;
            Kind = S7ValueKind.Byte;
        }

        private S7WriteItem(S7Address address, bool value)
        {
            Address = address;
            Data = new[] { value ? (byte)1 : (byte)0 };
            Kind = S7ValueKind.Bit;
        }

        public S7Address Address { get; }

        public byte[] Data { get; }

        public S7ValueKind Kind { get; }

        public static S7WriteItem WriteBit(S7Address address, bool value)
        {
            return new S7WriteItem(address, value);
        }
    }
}

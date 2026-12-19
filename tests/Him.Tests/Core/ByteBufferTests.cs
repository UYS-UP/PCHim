using Him.Core.Buffers;
using NUnit.Framework;

namespace Him.Tests.Core;

[TestFixture]
public class ByteBufferTests
{
    [Test]
    public void Write_And_ToArray_Preserves_BigEndian_Order()
    {
        var buffer = new ByteBuffer(2);

        buffer.WriteByte(0x01);
        buffer.WriteUInt16BigEndian(0x1234);
        buffer.Write(new byte[] { 0xAA, 0xBB });

        Assert.That(buffer.Length, Is.EqualTo(5));
        Assert.That(buffer.ToArray(), Is.EqualTo(new byte[] { 0x01, 0x12, 0x34, 0xAA, 0xBB }));
    }

    [Test]
    public void Clear_Resets_Length_And_Reuses_Buffer()
    {
        var buffer = new ByteBuffer();
        buffer.Write(new byte[] { 1, 2, 3 });

        buffer.Clear();
        buffer.WriteByte(9);

        Assert.That(buffer.Length, Is.EqualTo(1));
        Assert.That(buffer.ToArray(), Is.EqualTo(new byte[] { 9 }));
    }

    [Test]
    public void AsSpan_Returns_Written_Slice()
    {
        var buffer = new ByteBuffer();
        buffer.Write(new byte[] { 4, 5, 6 });

        Assert.That(buffer.AsSpan().ToArray(), Is.EqualTo(new byte[] { 4, 5, 6 }));
    }
}

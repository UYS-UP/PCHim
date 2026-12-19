using Him.Core.Points;
using NUnit.Framework;

namespace Him.Tests.Core;

[TestFixture]
public class PointValueTests
{
    [Test]
    public void Numeric_Values_RoundTrip_Through_Ulong_Storage()
    {
        Assert.That(PointValue.FromBoolean(true).GetBoolean(), Is.True);
        Assert.That(PointValue.FromBoolean(false).GetBoolean(), Is.False);
        Assert.That(PointValue.FromInt16(-12345).GetInt16(), Is.EqualTo((short)-12345));
        Assert.That(PointValue.FromUInt16(65000).GetUInt16(), Is.EqualTo((ushort)65000));
        Assert.That(PointValue.FromInt32(-123456789).GetInt32(), Is.EqualTo(-123456789));
        Assert.That(PointValue.FromUInt32(4000000000u).GetUInt32(), Is.EqualTo(4000000000u));
        Assert.That(PointValue.FromInt64(-1234567890123L).GetInt64(), Is.EqualTo(-1234567890123L));
        Assert.That(PointValue.FromUInt64(12345678901234567890UL).GetUInt64(), Is.EqualTo(12345678901234567890UL));
        Assert.That(PointValue.FromSingle(68.5f).GetSingle(), Is.EqualTo(68.5f));
        Assert.That(PointValue.FromDouble(-1234.5678).GetDouble(), Is.EqualTo(-1234.5678));
    }

    [Test]
    public void String_And_Bytes_Are_Stored_Without_Object_Boxing()
    {
        var text = PointValue.FromString("B20261218-01");
        Assert.That(text.Kind, Is.EqualTo(PointValueKind.String));
        Assert.That(text.GetString(), Is.EqualTo("B20261218-01"));

        var bytes = PointValue.FromBytes(new byte[] { 0x01, 0x02, 0x03 });
        Assert.That(bytes.Kind, Is.EqualTo(PointValueKind.Bytes));
        Assert.That(bytes.GetBytes().ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x03 }));

        Assert.That(text.Equals(PointValue.FromString("B20261218-01")), Is.True);
        Assert.That(text == PointValue.FromString("B20261218-02"), Is.False);
        Assert.That(bytes == PointValue.FromBytes(new byte[] { 0x01, 0x02, 0x03 }), Is.True);
    }

    [Test]
    public void TryGetDouble_Supports_Numeric_And_Bool_But_Not_String_Or_Bytes()
    {
        Assert.That(PointValue.FromInt16(-10).TryGetDouble(out var i16), Is.True);
        Assert.That(i16, Is.EqualTo(-10d));
        Assert.That(PointValue.FromSingle(12.5f).TryGetDouble(out var f32), Is.True);
        Assert.That(f32, Is.EqualTo(12.5d));
        Assert.That(PointValue.FromBoolean(true).TryGetDouble(out var boolean), Is.True);
        Assert.That(boolean, Is.EqualTo(1d));
        Assert.That(PointValue.FromString("1.0").TryGetDouble(out _), Is.False);
        Assert.That(PointValue.FromBytes(new byte[] { 1 }).TryGetDouble(out _), Is.False);
        Assert.That(PointValue.Empty.TryGetDouble(out _), Is.False);
    }

    [Test]
    public void Wrong_Kind_Access_Throws_InvalidOperationException()
    {
        var value = PointValue.FromInt32(1);

        Assert.Throws<InvalidOperationException>(() => value.GetBoolean());
        Assert.Throws<InvalidOperationException>(() => value.GetSingle());
        Assert.Throws<InvalidOperationException>(() => value.GetString());
        Assert.Throws<InvalidOperationException>(() => value.GetBytes());
    }

    [Test]
    public void PointSample_Records_DataType_SampleDuration_And_Value()
    {
        var timestamp = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var sample = new PointSample(
            "conn-1",
            "dev-1",
            "pt-1",
            "温度",
            "℃",
            PointValueKind.Float32,
            PointValue.FromSingle(68.5f),
            PointQuality.Good,
            timestamp,
            42,
            TimeSpan.FromMilliseconds(3.5));

        Assert.That(sample.ConnectionId, Is.EqualTo("conn-1"));
        Assert.That(sample.DeviceId, Is.EqualTo("dev-1"));
        Assert.That(sample.PointId, Is.EqualTo("pt-1"));
        Assert.That(sample.Name, Is.EqualTo("温度"));
        Assert.That(sample.Unit, Is.EqualTo("℃"));
        Assert.That(sample.DataType, Is.EqualTo(PointValueKind.Float32));
        Assert.That(sample.Value.GetSingle(), Is.EqualTo(68.5f));
        Assert.That(sample.Quality, Is.EqualTo(PointQuality.Good));
        Assert.That(sample.TimestampUtc, Is.EqualTo(timestamp));
        Assert.That(sample.Sequence, Is.EqualTo(42));
        Assert.That(sample.SampleDuration, Is.EqualTo(TimeSpan.FromMilliseconds(3.5)));
        Assert.That(sample.ErrorMessage, Is.Null);
    }
}

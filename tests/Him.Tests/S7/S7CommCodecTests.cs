using Him.S7;
using Him.S7.Protocol;
using NUnit.Framework;

namespace Him.Tests.S7;

[TestFixture]
public class S7CommCodecTests
{
    [Test]
    public void BuildSetupCommunicationParameters_And_Job_Header_Are_Correct()
    {
        var parameters = S7CommCodec.BuildSetupCommunicationParameters(1, 1, 960);
        Assert.That(parameters, Is.EqualTo(new byte[] { 0xF0, 0x00, 0x00, 0x01, 0x00, 0x01, 0x03, 0xC0 }));

        var pdu = S7CommCodec.BuildJob(0x0002, parameters, null);
        Assert.That(pdu, Is.EqualTo(new byte[]
        {
            0x32, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x08, 0x00, 0x00,
            0xF0, 0x00, 0x00, 0x01, 0x00, 0x01, 0x03, 0xC0
        }));
    }

    [Test]
    public void BuildReadVarParameters_Encodes_S7Any_Items()
    {
        var items = new[]
        {
            new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2),
            S7ReadItem.ReadBit(new S7Address(S7Area.DataBlock, 0, 1, 1))
        };

        var parameters = S7CommCodec.BuildReadVarParameters(items);

        Assert.That(parameters, Is.EqualTo(new byte[]
        {
            0x04, 0x02,
            0x12, 0x0A, 0x10, 0x02, 0x00, 0x02, 0x00, 0x01, 0x84, 0x00, 0x00, 0x10,
            0x12, 0x0A, 0x10, 0x01, 0x00, 0x01, 0x00, 0x01, 0x84, 0x00, 0x00, 0x01
        }));
    }

    [Test]
    public void BuildWriteVarParameters_And_Data_Encode_Bytes()
    {
        var items = new[] { new S7WriteItem(new S7Address(S7Area.DataBlock, 26, 1), new byte[] { 0x42, 0x8C, 0x00, 0x00 }) };

        var parameters = S7CommCodec.BuildWriteVarParameters(items);
        var data = S7CommCodec.BuildWriteVarData(items);

        Assert.That(parameters.Take(2), Is.EqualTo(new byte[] { 0x05, 0x01 }));
        Assert.That(parameters.Length, Is.EqualTo(14));
        Assert.That(data, Is.EqualTo(new byte[]
        {
            0x00, 0x04, 0x00, 0x20, 0x42, 0x8C, 0x00, 0x00
        }));
    }

    [Test]
    public void BuildWriteVarData_Pads_Odd_Items_Between_Items()
    {
        var items = new[]
        {
            new S7WriteItem(new S7Address(S7Area.DataBlock, 0, 1), new byte[] { 0x03 }),
            new S7WriteItem(new S7Address(S7Area.DataBlock, 2, 1), new byte[] { 0x00, 0x7D })
        };

        var data = S7CommCodec.BuildWriteVarData(items);

        Assert.That(data, Is.EqualTo(new byte[]
        {
            0x00, 0x04, 0x00, 0x08, 0x03, 0x00,
            0x00, 0x04, 0x00, 0x10, 0x00, 0x7D
        }));
    }

    [Test]
    public void ParseAckData_Validates_Reference_And_Classifies_Header_Errors()
    {
        var success = new byte[]
        {
            0x32, 0x03, 0x00, 0x00, 0x00, 0x07, 0x00, 0x02, 0x00, 0x01, 0x00, 0x00,
            0x05, 0x01, 0xFF
        };
        var response = S7CommCodec.ParseAckData(success, 7);
        Assert.That(response.Parameters, Is.EqualTo(new byte[] { 0x05, 0x01 }));
        Assert.That(response.Data, Is.EqualTo(new byte[] { 0xFF }));

        Assert.Throws<S7ProtocolException>(() => S7CommCodec.ParseAckData(success, 8));

        var appError = new byte[]
        {
            0x32, 0x03, 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00, 0x81, 0x04
        };
        var exception = Assert.Throws<S7ProtocolException>(() => S7CommCodec.ParseAckData(appError, 7))!;
        Assert.That(exception.Fatal, Is.True);
        Assert.That(exception.Error.Category, Is.EqualTo(S7ErrorCategory.Connection));

        var objectError = new byte[]
        {
            0x32, 0x03, 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00, 0x82, 0x05
        };
        var objectException = Assert.Throws<S7ProtocolException>(() => S7CommCodec.ParseAckData(objectError, 7))!;
        Assert.That(objectException.Fatal, Is.False);
        Assert.That(objectException.Error.Category, Is.EqualTo(S7ErrorCategory.Device));
        Assert.That(objectException.Error.HeaderErrorClass, Is.EqualTo(S7HeaderErrorClass.ObjectDefinition));
    }

    [Test]
    public void ParseReadVarResponse_Handles_Padding_And_Item_Errors()
    {
        var items = new[]
        {
            new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 1), 1),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2)
        };
        var response = new S7JobResponse(
            new byte[] { 0x04, 0x02 },
            new byte[]
            {
                0xFF, 0x04, 0x00, 0x08, 0x03, 0x00,
                0xFF, 0x04, 0x00, 0x10, 0x00, 0x7D
            });

        var results = S7CommCodec.ParseReadVarResponse(response, items);
        Assert.That(results[0].IsSuccess, Is.True);
        Assert.That(results[0].Data, Is.EqualTo(new byte[] { 0x03 }));
        Assert.That(results[1].IsSuccess, Is.True);
        Assert.That(results[1].Data, Is.EqualTo(new byte[] { 0x00, 0x7D }));

        var mixedItems = new[]
        {
            new S7ReadItem(new S7Address(S7Area.DataBlock, 0, 999), 2),
            new S7ReadItem(new S7Address(S7Area.DataBlock, 2, 1), 2)
        };
        var mixedResponse = new S7JobResponse(
            new byte[] { 0x04, 0x02 },
            new byte[]
            {
                0x0A, 0x00, 0x00, 0x00,
                0xFF, 0x04, 0x00, 0x10, 0x00, 0x7D
            });

        var mixed = S7CommCodec.ParseReadVarResponse(mixedResponse, mixedItems);
        Assert.That(mixed[0].IsSuccess, Is.False);
        Assert.That(mixed[0].Error.ItemReturnCode, Is.EqualTo(S7ItemReturnCode.ObjectDoesNotExist));
        Assert.That(mixed[1].IsSuccess, Is.True);
        Assert.That(mixed[1].Data, Is.EqualTo(new byte[] { 0x00, 0x7D }));
    }

    [Test]
    public void ParseWriteVarResponse_Returns_Item_Level_Errors()
    {
        var items = new[]
        {
            new S7WriteItem(new S7Address(S7Area.DataBlock, 2, 1), new byte[] { 0x00, 0x01 }),
            new S7WriteItem(new S7Address(S7Area.DataBlock, 4, 1), new byte[] { 0x00, 0x02 })
        };
        var response = new S7JobResponse(new byte[] { 0x05, 0x02 }, new byte[] { 0xFF, 0x0A });

        var results = S7CommCodec.ParseWriteVarResponse(response, items);
        Assert.That(results[0].IsSuccess, Is.True);
        Assert.That(results[1].IsSuccess, Is.False);
        Assert.That(results[1].Error.ItemReturnCode, Is.EqualTo(S7ItemReturnCode.ObjectDoesNotExist));
    }
}

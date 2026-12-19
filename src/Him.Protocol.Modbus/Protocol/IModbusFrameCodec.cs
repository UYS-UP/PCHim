using System.Threading;
using System.Threading.Tasks;
using Him.Protocol.Modbus.Transport;

namespace Him.Protocol.Modbus.Protocol
{
    internal interface IModbusFrameCodec
    {
        Task<FrameExchangeResult> ExchangeAsync(
            ITransport transport,
            byte unitId,
            ModbusRequest request,
            CancellationToken loopToken,
            CancellationToken exchangeToken);
    }
}

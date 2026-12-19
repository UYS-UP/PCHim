using System.Threading.Tasks;
using Him.Protocol.Modbus.Protocol;

namespace Him.Protocol.Modbus.Runtime
{
    internal sealed class MailboxMessage
    {
        public MailboxMessage(
            long requestId,
            long epoch,
            ModbusDeviceRuntime device,
            ModbusRequest request,
            long deadlineTimestamp,
            TaskCompletionSource<ModbusResult<byte[]>> completion)
        {
            RequestId = requestId;
            Epoch = epoch;
            Device = device;
            Request = request;
            DeadlineTimestamp = deadlineTimestamp;
            Completion = completion;
        }

        public long RequestId { get; }

        public long Epoch { get; }

        public ModbusDeviceRuntime Device { get; }

        public ModbusRequest Request { get; }

        public long DeadlineTimestamp { get; }

        public TaskCompletionSource<ModbusResult<byte[]>> Completion { get; }
    }
}

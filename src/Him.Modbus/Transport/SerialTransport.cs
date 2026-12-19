using System;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Connections.Transport;

namespace Him.Modbus.Transport
{
    public sealed class SerialTransport : ITransport
    {
        private const int WRITE_TIMEOUT_MILLISECONDS = 1000;

        private readonly SerialPortConfig _config;
        private readonly ILogger<SerialTransport> _logger;
        private readonly object _sync = new object();
        private SerialPort? _port;
        private bool _disposed;

        public SerialTransport(SerialPortConfig config, ILogger<SerialTransport>? logger = null)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var errors = config.Validate();
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" ", errors), nameof(config));
            }

            _config = config;
            _logger = logger ?? NullLogger<SerialTransport>.Instance;
        }

        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    return _port != null;
                }
            }
        }

        public Task OpenAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(SerialTransport));
                }

                if (_port != null)
                {
                    return Task.CompletedTask;
                }
            }

            var port = new SerialPort(
                _config.PortName,
                _config.BaudRate,
                _config.Parity,
                _config.DataBits,
                _config.StopBits)
            {
                Handshake = _config.Handshake,
                ReadTimeout = Math.Max(1, (int)Math.Ceiling(_config.ReadSliceTimeout.TotalMilliseconds)),
                WriteTimeout = WRITE_TIMEOUT_MILLISECONDS,
                ReadBufferSize = 4096,
                WriteBufferSize = 2048
            };

            try
            {
                // 同步 API：避免 SerialPort 异步读写在不同平台上的取消与超时问题。
                port.Open();

                var rtsControlledByHandshake =
                    _config.Handshake == Handshake.RequestToSend ||
                    _config.Handshake == Handshake.RequestToSendXOnXOff;
                if (!rtsControlledByHandshake)
                {
                    port.RtsEnable = _config.RtsEnable;
                }

                port.DiscardInBuffer();
                port.DiscardOutBuffer();

                lock (_sync)
                {
                    if (_disposed)
                    {
                        port.Close();
                        port.Dispose();
                        throw new ObjectDisposedException(nameof(SerialTransport));
                    }

                    _port = port;
                }

                _logger.LogInformation(
                    "串口已打开 {PortName}, BaudRate={BaudRate}, Parity={Parity}, DataBits={DataBits}, StopBits={StopBits}, Handshake={Handshake}, RtsEnable={RtsEnable}",
                    _config.PortName,
                    _config.BaudRate,
                    _config.Parity,
                    _config.DataBits,
                    _config.StopBits,
                    _config.Handshake,
                    _config.RtsEnable);
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                try
                {
                    port.Dispose();
                }
                catch
                {
                }

                _logger.LogWarning(ex, "串口打开失败 {PortName}。", _config.PortName);
                throw;
            }
        }

        public Task CloseAsync()
        {
            SerialPort? port;
            lock (_sync)
            {
                port = _port;
                _port = null;
            }

            if (port == null)
            {
                return Task.CompletedTask;
            }

            try
            {
                port.DiscardInBuffer();
            }
            catch
            {
            }

            try
            {
                port.Close();
            }
            catch
            {
            }

            try
            {
                port.Dispose();
            }
            catch
            {
            }

            _logger.LogInformation("串口已关闭 {PortName}。", _config.PortName);
            return Task.CompletedTask;
        }

        public Task DiscardInputAsync()
        {
            var port = GetPort();
            try
            {
                port.DiscardInBuffer();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                // 串口已关闭时忽略，后续读写会返回明确错误。
            }

            return Task.CompletedTask;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var port = GetPort();
            try
            {
                var data = buffer.ToArray();
                port.Write(data, 0, data.Length);
                return Task.CompletedTask;
            }
            catch (TimeoutException ex)
            {
                return Task.FromException(new IOException("串口写入超时。", ex));
            }
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length == 0)
            {
                return Task.FromResult(0);
            }

            var port = GetPort();
            try
            {
                // 同步读取，ReadTimeout 作为切片超时；调用方负责检查取消和残帧超时。
                if (MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var segment) && segment.Array != null)
                {
                    return Task.FromResult(port.Read(segment.Array, segment.Offset, segment.Count));
                }

                var temp = new byte[buffer.Length];
                var count = port.Read(temp, 0, temp.Length);
                temp.AsSpan(0, count).CopyTo(buffer.Span);
                return Task.FromResult(count);
            }
            catch (TimeoutException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromException<int>(new OperationCanceledException(cancellationToken));
                }

                return Task.FromException<int>(new TimeoutException("串口读取切片超时。"));
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException || ex is UnauthorizedAccessException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromException<int>(new OperationCanceledException(cancellationToken));
                }

                return Task.FromException<int>(new IOException("串口已关闭或不可用。", ex));
            }
        }

        public async ValueTask DisposeAsync()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            await CloseAsync().ConfigureAwait(false);
        }

        private SerialPort GetPort()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(SerialTransport));
                }

                if (_port == null)
                {
                    throw new InvalidOperationException("串口尚未打开。");
                }

                return _port;
            }
        }
    }
}

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Him.Protocol.Modbus.Transport
{
    public sealed class TcpTransport : ITransport
    {
        private readonly string _host;
        private readonly int _port;
        private readonly ILogger<TcpTransport> _logger;
        private readonly object _sync = new object();

        private TcpClient? _client;
        private NetworkStream? _stream;
        private bool _disposed;

        public TcpTransport(string host, int port, ILogger<TcpTransport>? logger = null)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                throw new ArgumentException("Host 不能为空。", nameof(host));
            }

            if (port < 1 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Port 超出范围 1-65535。");
            }

            _host = host;
            _port = port;
            _logger = logger ?? NullLogger<TcpTransport>.Instance;
        }

        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    return _stream != null;
                }
            }
        }

        public async Task OpenAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "超时时间必须大于 0。");
            }

            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(TcpTransport));
                }

                if (_stream != null)
                {
                    return;
                }
            }

            TcpClient? connectedClient = null;
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(timeout);

                var addresses = await ResolveAddressesAsync(timeoutCts.Token).ConfigureAwait(false);
                Exception? lastError = null;

                foreach (var address in addresses)
                {
                    if (timeoutCts.IsCancellationRequested)
                    {
                        break;
                    }

                    var client = new TcpClient();
                    var connected = false;
                    using (timeoutCts.Token.Register(() =>
                    {
                        try
                        {
                            client.Close();
                        }
                        catch
                        {
                        }
                    }))
                    {
                        try
                        {
                            await client.ConnectAsync(address, _port).ConfigureAwait(false);
                            connected = true;
                        }
                        catch (Exception ex) when (ex is SocketException ||
                                                   ex is ObjectDisposedException ||
                                                   ex is InvalidOperationException ||
                                                   ex is OperationCanceledException)
                        {
                            lastError = ex;
                        }
                    }

                    if (connected && !timeoutCts.IsCancellationRequested)
                    {
                        connectedClient = client;
                        break;
                    }

                    client.Dispose();
                }

                if (connectedClient == null)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    if (timeoutCts.IsCancellationRequested)
                    {
                        throw new TimeoutException($"连接 {_host}:{_port} 超时。");
                    }

                    throw lastError ?? new SocketException((int)SocketError.NotConnected);
                }

                var stream = connectedClient.GetStream();
                lock (_sync)
                {
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(TcpTransport));
                    }

                    _client = connectedClient;
                    _stream = stream;
                }

                _logger.LogInformation("TCP 已连接 {Host}:{Port}", _host, _port);
            }
            catch (Exception ex)
            {
                connectedClient?.Dispose();
                _logger.LogWarning(ex, "TCP 连接失败 {Host}:{Port}", _host, _port);
                throw;
            }
        }

        public Task CloseAsync()
        {
            NetworkStream? stream;
            TcpClient? client;
            lock (_sync)
            {
                stream = _stream;
                client = _client;
                _stream = null;
                _client = null;
            }

            if (stream == null && client == null)
            {
                return Task.CompletedTask;
            }

            try
            {
                stream?.Dispose();
            }
            catch
            {
                // 关闭阶段忽略底层释放异常
            }

            try
            {
                client?.Dispose();
            }
            catch
            {
                // 关闭阶段忽略底层释放异常
            }

            _logger.LogInformation("TCP 已断开 {Host}:{Port}", _host, _port);
            return Task.CompletedTask;
        }

        public Task DiscardInputAsync()
        {
            return Task.CompletedTask;
        }

        public async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            var stream = GetStream();
            await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var stream = GetStream();
            return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            lock (_sync)
            {
                _disposed = true;
            }

            await CloseAsync().ConfigureAwait(false);
        }

        private async Task<IPAddress[]> ResolveAddressesAsync(CancellationToken cancellationToken)
        {
            if (IPAddress.TryParse(_host, out var address))
            {
                return new[] { address };
            }

            var dnsTask = Dns.GetHostAddressesAsync(_host);
            var delayTask = Task.Delay(Timeout.Infinite, cancellationToken);
            var completed = await Task.WhenAny(dnsTask, delayTask).ConfigureAwait(false);
            if (completed != dnsTask)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException($"解析主机 {_host} 超时。");
            }

            return await dnsTask.ConfigureAwait(false);
        }

        private NetworkStream GetStream()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(TcpTransport));
                }

                if (_stream == null)
                {
                    throw new InvalidOperationException("TCP 传输尚未连接。");
                }

                return _stream;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;

namespace Him.S7
{
    public enum S7DeviceStatus : byte
    {
        Unknown = 0,
        Online = 1,
        Offline = 2
    }

    public sealed class S7DeviceSnapshot
    {
        public S7DeviceSnapshot(
            string deviceId,
            S7DeviceStatus status,
            S7Error? lastError,
            DateTime lastUpdatedUtc)
        {
            DeviceId = deviceId;
            Status = status;
            LastError = lastError;
            LastUpdatedUtc = lastUpdatedUtc;
        }

        public string DeviceId { get; }

        public S7DeviceStatus Status { get; }

        public S7Error? LastError { get; }

        public DateTime LastUpdatedUtc { get; }
    }

    public sealed class S7DeviceRuntime
    {
        private readonly object _updateLock = new object();
        private S7DeviceSnapshot _snapshot;

        internal S7DeviceRuntime(S7DeviceConfig config)
        {
            DeviceId = config.DeviceId;
            _snapshot = new S7DeviceSnapshot(DeviceId, S7DeviceStatus.Unknown, null, DateTime.UtcNow);
        }

        public string DeviceId { get; }

        public S7DeviceSnapshot Snapshot => Volatile.Read(ref _snapshot);

        internal void ReportSuccess()
        {
            Update(S7DeviceStatus.Online, null);
        }

        internal void ReportFailure(S7Error error)
        {
            var reachable = error.Category == S7ErrorCategory.Device || error.Category == S7ErrorCategory.Verification;
            Update(reachable ? S7DeviceStatus.Online : S7DeviceStatus.Offline, error);
        }

        internal void MarkOffline(S7Error error)
        {
            Update(S7DeviceStatus.Offline, error);
        }

        private void Update(S7DeviceStatus status, S7Error? error)
        {
            lock (_updateLock)
            {
                _snapshot = new S7DeviceSnapshot(DeviceId, status, error, DateTime.UtcNow);
            }
        }
    }

    public sealed class S7DeviceManager
    {
        private readonly S7DeviceRuntime? _device;

        internal S7DeviceManager(System.Collections.Generic.IEnumerable<S7DeviceConfig> configs)
        {
            foreach (var config in configs)
            {
                _device = new S7DeviceRuntime(config);
                break;
            }
        }

        public bool TryGet(string deviceId, out S7DeviceRuntime device)
        {
            if (_device != null && string.Equals(_device.DeviceId, deviceId, StringComparison.Ordinal))
            {
                device = _device;
                return true;
            }

            device = null!;
            return false;
        }

        public IReadOnlyList<S7DeviceRuntime> GetDevices()
        {
            return _device == null ? Array.Empty<S7DeviceRuntime>() : new[] { _device };
        }

        internal void MarkAllOffline(S7Error error)
        {
            _device?.MarkOffline(error);
        }
    }
}

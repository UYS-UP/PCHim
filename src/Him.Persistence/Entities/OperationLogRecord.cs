using System;

namespace Him.Persistence.Entities
{
    public sealed class OperationLogRecord
    {
        public long Id { get; set; }

        public DateTime TimestampUtc { get; set; }

        public long? UserId { get; set; }

        public string Username { get; set; } = string.Empty;

        public string Category { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public string Target { get; set; } = string.Empty;

        public bool IsSuccess { get; set; }

        public string Detail { get; set; } = string.Empty;
    }
}

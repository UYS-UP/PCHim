CREATE TABLE IF NOT EXISTS point_history (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    connection_id TEXT NOT NULL,
    device_id TEXT NOT NULL,
    point_id TEXT NOT NULL,
    point_name TEXT NOT NULL DEFAULT '',
    unit TEXT NOT NULL DEFAULT '',
    data_type INTEGER NOT NULL,
    value_kind INTEGER NOT NULL,
    value_number REAL NULL,
    value_text TEXT NOT NULL,
    quality INTEGER NOT NULL,
    timestamp_utc TEXT NOT NULL,
    timestamp_ms INTEGER NOT NULL,
    sequence INTEGER NOT NULL,
    error_message TEXT NOT NULL DEFAULT ''
);

CREATE INDEX IF NOT EXISTS ix_point_history_point_time
    ON point_history(connection_id, device_id, point_id, timestamp_ms DESC);
CREATE INDEX IF NOT EXISTS ix_point_history_timestamp
    ON point_history(timestamp_ms);

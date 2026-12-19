CREATE TABLE IF NOT EXISTS users (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    username TEXT NOT NULL COLLATE NOCASE UNIQUE,
    password_hash TEXT NOT NULL,
    status INTEGER NOT NULL DEFAULT 0,
    last_login_at_utc TEXT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_users_username ON users(username COLLATE NOCASE);

CREATE TABLE IF NOT EXISTS permissions (
    id INTEGER PRIMARY KEY,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    module TEXT NOT NULL,
    description TEXT NOT NULL,
    sort_order INTEGER NOT NULL
);

INSERT OR IGNORE INTO permissions(id, code, name, module, description, sort_order) VALUES
    (1, 'users.manage', '权限控制管理', '权限控制', '进入权限控制页面，添加、修改、删除用户并分配权限', 1),
    (2, 'config.manage', '系统配置管理', '系统配置', '维护工程配置与连接配置', 2),
    (3, 'devices.view', '设备监控查看', '设备监控', '查看设备状态与实时数据', 3),
    (4, 'devices.write', '设备写操作', '设备监控', '向设备下发写命令', 4),
    (5, 'alarms.view', '报警查看', '报警管理', '查看实时报警与历史报警', 5),
    (6, 'alarms.ack', '报警确认', '报警管理', '确认当前报警', 6),
    (7, 'traffic.view', '报文监视查看', '通信诊断', '查看通信收发 Hex 报文', 7);

CREATE TABLE IF NOT EXISTS user_permissions (
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    permission_id INTEGER NOT NULL REFERENCES permissions(id) ON DELETE CASCADE,
    PRIMARY KEY (user_id, permission_id)
);

CREATE INDEX IF NOT EXISTS ix_user_permissions_permission_id ON user_permissions(permission_id);

CREATE TABLE IF NOT EXISTS alarm_history (
    incident_id TEXT PRIMARY KEY,
    connection_id TEXT NOT NULL,
    device_id TEXT NOT NULL,
    point_id TEXT NOT NULL,
    point_name TEXT NOT NULL DEFAULT '',
    level INTEGER NOT NULL,
    threshold_kind INTEGER NOT NULL,
    trigger_value REAL NOT NULL,
    threshold_value REAL NOT NULL,
    status INTEGER NOT NULL,
    latch_until_acknowledged INTEGER NOT NULL DEFAULT 1,
    is_closed INTEGER NOT NULL DEFAULT 0,
    close_reason TEXT NOT NULL DEFAULT '',
    started_at_utc TEXT NOT NULL,
    last_changed_at_utc TEXT NOT NULL,
    acknowledged_at_utc TEXT NULL,
    returned_at_utc TEXT NULL,
    cleared_at_utc TEXT NULL,
    acknowledged_by_user_id INTEGER NULL,
    acknowledged_by_username TEXT NOT NULL DEFAULT ''
);

CREATE INDEX IF NOT EXISTS ix_alarm_history_point_time
    ON alarm_history(connection_id, device_id, point_id, started_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_alarm_history_started
    ON alarm_history(started_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_alarm_history_status
    ON alarm_history(status);

CREATE TABLE IF NOT EXISTS operation_logs (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    timestamp_utc TEXT NOT NULL,
    user_id INTEGER NULL,
    username TEXT NOT NULL DEFAULT '',
    category TEXT NOT NULL,
    action TEXT NOT NULL,
    target TEXT NOT NULL DEFAULT '',
    is_success INTEGER NOT NULL,
    detail TEXT NOT NULL DEFAULT ''
);

CREATE INDEX IF NOT EXISTS ix_operation_logs_timestamp
    ON operation_logs(timestamp_utc DESC);
CREATE INDEX IF NOT EXISTS ix_operation_logs_category_time
    ON operation_logs(category, timestamp_utc DESC);

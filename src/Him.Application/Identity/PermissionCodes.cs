using System.Collections.Generic;
using Him.Persistence.Entities;

namespace Him.Application.Identity
{
    public static class PermissionCodes
    {
        public const string UsersManage = "users.manage";
        public const string ConfigManage = "config.manage";
        public const string DevicesView = "devices.view";
        public const string DevicesWrite = "devices.write";
        public const string AlarmsView = "alarms.view";
        public const string AlarmsAck = "alarms.ack";
        public const string TrafficView = "traffic.view";

        public static IReadOnlyList<PermissionEntity> CreateDefaultPermissions()
        {
            return new[]
            {
                new PermissionEntity { Id = 1, Code = UsersManage, Name = "权限控制管理", Module = "权限控制", Description = "进入权限控制页面，添加、修改、删除用户并分配权限", SortOrder = 1 },
                new PermissionEntity { Id = 2, Code = ConfigManage, Name = "系统配置管理", Module = "系统配置", Description = "维护工程配置与连接配置", SortOrder = 2 },
                new PermissionEntity { Id = 3, Code = DevicesView, Name = "设备监控查看", Module = "设备监控", Description = "查看设备状态与实时数据", SortOrder = 3 },
                new PermissionEntity { Id = 4, Code = DevicesWrite, Name = "设备写操作", Module = "设备监控", Description = "向设备下发写命令", SortOrder = 4 },
                new PermissionEntity { Id = 5, Code = AlarmsView, Name = "报警查看", Module = "报警管理", Description = "查看实时报警与历史报警", SortOrder = 5 },
                new PermissionEntity { Id = 6, Code = AlarmsAck, Name = "报警确认", Module = "报警管理", Description = "确认当前报警", SortOrder = 6 },
                new PermissionEntity { Id = 7, Code = TrafficView, Name = "报文监视查看", Module = "通信诊断", Description = "查看通信收发 Hex 报文", SortOrder = 7 }
            };
        }
    }
}

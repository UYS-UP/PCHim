using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class ModbusDeviceNodeViewModel : DeviceNodeViewModel
    {
        public override string TypeLabel => "Modbus 设备";

        [ObservableProperty]
        private int unitId = 1;

        internal void ApplyJsonConfig(ModbusDeviceJsonConfig config)
        {
            ApplyDeviceConfig(config);
            UnitId = config.UnitId;
        }

        public override DeviceJsonConfig ToJsonConfig()
        {
            return PopulateCommon(new ModbusDeviceJsonConfig
            {
                UnitId = UnitId
            });
        }
    }
}

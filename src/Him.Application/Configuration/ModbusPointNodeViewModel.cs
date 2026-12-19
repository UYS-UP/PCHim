using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class ModbusPointNodeViewModel : PointNodeViewModel
    {
        public override string TypeLabel => "Modbus 点位";

        [ObservableProperty]
        private ModbusRegisterTypeJsonConfig registerType = ModbusRegisterTypeJsonConfig.HoldingRegister;

        [ObservableProperty]
        private int address;

        internal void ApplyJsonConfig(ModbusPointJsonConfig config)
        {
            ApplyPointConfig(config);
            RegisterType = config.RegisterType;
            Address = config.Address;
        }

        public override PointJsonConfig ToJsonConfig()
        {
            return PopulatePointConfig(new ModbusPointJsonConfig
            {
                RegisterType = RegisterType,
                Address = Address
            });
        }
    }
}

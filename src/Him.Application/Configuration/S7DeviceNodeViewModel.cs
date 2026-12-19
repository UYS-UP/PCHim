using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class S7DeviceNodeViewModel : DeviceNodeViewModel
    {
        public override string TypeLabel => "S7 设备";

        internal void ApplyJsonConfig(S7DeviceJsonConfig config)
        {
            ApplyDeviceConfig(config);
        }

        public override DeviceJsonConfig ToJsonConfig()
        {
            return PopulateCommon(new S7DeviceJsonConfig());
        }
    }
}

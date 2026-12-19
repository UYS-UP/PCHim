using CommunityToolkit.Mvvm.ComponentModel;
using Him.Configuration;

namespace Him.Application.Configuration
{
    public sealed partial class S7PointNodeViewModel : PointNodeViewModel
    {
        public override string TypeLabel => "S7 点位";

        [ObservableProperty]
        private S7AreaJsonConfig area = S7AreaJsonConfig.DataBlock;

        [ObservableProperty]
        private int dbNumber = 1;

        [ObservableProperty]
        private int byteOffset;

        [ObservableProperty]
        private int bitOffset;

        internal void ApplyJsonConfig(S7PointJsonConfig config)
        {
            ApplyPointConfig(config);
            Area = config.Area;
            DbNumber = config.DbNumber;
            ByteOffset = config.ByteOffset;
            BitOffset = config.BitOffset;
        }

        public override PointJsonConfig ToJsonConfig()
        {
            return PopulatePointConfig(new S7PointJsonConfig
            {
                Area = Area,
                DbNumber = DbNumber,
                ByteOffset = ByteOffset,
                BitOffset = BitOffset
            });
        }
    }
}

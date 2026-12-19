using System;
using System.Globalization;
using System.Windows.Data;

namespace Him.Desktop.Converters
{
    public sealed class CountToOpacityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is int count && count > 0 ? 1d : 0.36d;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}

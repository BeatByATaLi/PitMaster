using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace StackerUI
{
    // 342 -> "05:42"
    public sealed class SecondsToMmSs : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var s = value is int i ? i : 0;
            if (s < 0) s = 0;
            return $"{s / 60:00}:{s % 60:00}";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    // >300s = orange; <=300s = red-ish
    public sealed class CountdownToBrush : IValueConverter
    {
        public Brush Orange { get; set; } = new SolidColorBrush(Color.FromRgb(255, 165, 0));
        public Brush Redish { get; set; } = new SolidColorBrush(Color.FromRgb(220, 80, 80));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var s = value is int i ? i : 0;
            return s <= 300 ? Redish : Orange;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public sealed class BoolToBrush : IValueConverter
    {
        public Brush TrueBrush { get; set; } = new SolidColorBrush(Color.FromRgb(255, 92, 92));
        public Brush FalseBrush { get; set; } = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var flag = value is bool b && b;
            return flag ? TrueBrush : FalseBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public sealed class TimeSpanToMmSs : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TimeSpan ts)
            {
                if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
                return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}";
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }
}
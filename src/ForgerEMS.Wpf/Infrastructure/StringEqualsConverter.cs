using System;
using System.Globalization;
using System.Windows.Data;

namespace VentoyToolkitSetup.Wpf.Infrastructure;

/// <summary>True when every bound value is the same text. Used to mark the active filter.</summary>
public sealed class StringEqualsConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length > 1 && values[0] is string first &&
        string.Equals(first, values[1] as string, StringComparison.OrdinalIgnoreCase);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

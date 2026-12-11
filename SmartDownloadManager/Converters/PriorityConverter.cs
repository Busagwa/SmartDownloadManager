using System.Globalization;
using System.Windows.Data;

namespace NovaDM.Converters;

/// <summary>
/// Renders the numeric priority as a word. The grid binds the stored value (0/1/2); showing "1" would mean
/// nothing to anyone.
/// </summary>
public sealed class PriorityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        2 => "High",
        1 => "Normal",
        _ => "Low"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException("Priority is changed through the menu.");
}

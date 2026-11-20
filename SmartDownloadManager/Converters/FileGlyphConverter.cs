using System.Globalization;
using System.Windows.Data;
using NovaDM.Helpers;

namespace NovaDM.Converters;

/// <summary>FileCategory to a Segoe Fluent Icons / Segoe MDL2 Assets glyph.</summary>
public sealed class FileGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is FileCategory category
            ? category switch
            {
                FileCategory.Video => "\uE714",
                FileCategory.Music => "\uE8D6",
                FileCategory.Documents => "\uE8A5",
                FileCategory.Compressed => "\uF012",
                FileCategory.Programs => "\uE71D",
                _ => "\uE7C3"
            }
            : "\uE7C3";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
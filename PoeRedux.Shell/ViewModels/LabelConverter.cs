using Avalonia.Data.Converters;
using PoeRedux.Patches.ModColors;
using System.Globalization;

namespace PoeRedux.ViewModels;

/// <summary>Words for enum values shown in the window.</summary>
public sealed class LabelConverter : IValueConverter
{
    public static LabelConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        LineFilter.All => "All lines",
        LineFilter.Colored => "Colored",
        LineFilter.NotColored => "Not colored",
        LineFilter.Dangerous => ModColorDefaults.Dangerous,
        LineFilter.Annoying => ModColorDefaults.Annoying,
        LineFilter.Good => ModColorDefaults.Good,
        LineFilter.Great => ModColorDefaults.Great,
        LineFilter.Neutral => ModColorDefaults.Neutral,
        _ => value?.ToString(),
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

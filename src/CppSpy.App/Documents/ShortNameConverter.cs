using System.Globalization;
using System.Windows.Data;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class ShortNameConverter : IValueConverter
{
    public const int Limit = 40;

    public static ShortNameConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? AssetQuery.ShortName(text, Limit) : value ?? string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

using Avalonia.Data.Converters;

namespace v2rayN.Desktop.Converters;

public class SubscriptionColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string text && Color.TryParse(text, out var color) ? new SolidColorBrush(color) : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

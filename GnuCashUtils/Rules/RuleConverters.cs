using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace GnuCashUtils.Rules;

/// <summary>Disabled rules are dimmed, not hidden.</summary>
public class EnabledToOpacityConverter : IValueConverter
{
    public static readonly EnabledToOpacityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is false ? 0.5 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

public class StopToTextConverter : IValueConverter
{
    public static readonly StopToTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is false ? "continues" : "stops";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

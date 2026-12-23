using Avalonia.Data.Converters;
using Avalonia.Media;

namespace GnuCashUtils.Prices;

public static class PricesConverters
{
    private static readonly IBrush Gain = new SolidColorBrush(Color.Parse("#1B7F3B"));
    private static readonly IBrush Loss = new SolidColorBrush(Color.Parse("#B3261E"));

    public static readonly IValueConverter ChangeToBrush =
        new FuncValueConverter<decimal?, IBrush>(change => change switch
        {
            > 0 => Gain,
            < 0 => Loss,
            _ => Brushes.Gray
        });

    public static readonly IValueConverter IsErrorToBrush =
        new FuncValueConverter<bool, IBrush>(isError => isError ? Loss : Brushes.DimGray);
}

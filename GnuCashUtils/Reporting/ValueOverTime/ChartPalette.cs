namespace GnuCashUtils.Reporting.ValueOverTime;

public static class ChartPalette
{
    public static readonly string[] Colors =
        ["#1976D2", "#43A047", "#F57C00", "#8E24AA", "#00838F", "#C62828", "#6D4C41", "#546E7A"];

    public static string ColorFor(int index) => Colors[index % Colors.Length];
}

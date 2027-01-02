using System.Text.RegularExpressions;

namespace GnuCashUtils.Nyl;

/// <summary>The four kinds of fund purchase a NYL export contains. Each maps to one offset account per NYL account.</summary>
public enum NylKind
{
    Dividends,
    Purchases,
    LongTermCapGains,
    ShortTermCapGains,
}

public static class NylKinds
{
    // Order matters: "STCG REIN" must not be mistaken for a long-term "CAP GAIN REIN".
    private static readonly (Regex Pattern, NylKind Kind)[] Patterns =
    [
        (new Regex(@"\bSTCG\b|SHORT\s*TERM", RegexOptions.IgnoreCase | RegexOptions.Compiled), NylKind.ShortTermCapGains),
        (new Regex(@"CAP\s*GAIN|\bLTCG\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), NylKind.LongTermCapGains),
        (new Regex(@"INCOME\s*REIN|DIVIDEND", RegexOptions.IgnoreCase | RegexOptions.Compiled), NylKind.Dividends),
        (new Regex(@"\bCONT(R\w*)?\b|PURCHASE", RegexOptions.IgnoreCase | RegexOptions.Compiled), NylKind.Purchases),
    ];

    /// <summary>The kind of a Transaction Type (rate already removed), or null when it isn't one we recognise.</summary>
    public static NylKind? Classify(string transactionType)
    {
        foreach (var (pattern, kind) in Patterns)
            if (pattern.IsMatch(transactionType))
                return kind;
        return null;
    }
}

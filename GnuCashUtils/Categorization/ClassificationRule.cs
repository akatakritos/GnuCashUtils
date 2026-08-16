using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GnuCashUtils.Categorization;

public class ClassificationRule
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal? AmountLt { get; set; }
    public decimal? AmountGt { get; set; }
    public decimal? AmountEq { get; set; }
    public string Category { get; set; } = "";

    public bool Matches(string description, decimal amount)
    {
        if (!Regex.IsMatch(description, Description, RegexOptions.IgnoreCase))
            return false;

        if (AmountLt is { } lt && !(amount < lt))
            return false;

        if (AmountGt is { } gt && !(amount > gt))
            return false;

        if (AmountEq is { } eq && amount != eq)
            return false;

        return true;
    }
}

public static class ClassificationRuleMatcher
{
    public static ClassificationRule? Match(IEnumerable<ClassificationRule> rules, string description, decimal amount)
        => rules.FirstOrDefault(rule => rule.Matches(description, amount));
}

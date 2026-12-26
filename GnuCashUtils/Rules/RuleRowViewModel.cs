using System.Collections.Generic;
using System.Globalization;
using GnuCashUtils.Core;
using ReactiveUI.SourceGenerators;

namespace GnuCashUtils.Rules;

/// <summary>One editable line in the rules editor. Amounts are text so a half-typed number doesn't lose the edit.</summary>
public partial class RuleRowViewModel : ViewModelBase
{
    [Reactive] public partial string Name { get; set; } = "";
    [Reactive] public partial string Description { get; set; } = "";
    [Reactive] public partial string MinAmount { get; set; } = "";
    [Reactive] public partial string MaxAmount { get; set; } = "";
    [Reactive] public partial string Bank { get; set; } = "";
    [Reactive] public partial string Account { get; set; } = "";
    [Reactive] public partial string NewDescription { get; set; } = "";

    /// <summary>Problems with this row, shown next to it. Refreshed by the screen after every edit.</summary>
    [Reactive] public partial string Problems { get; set; } = "";

    public static RuleRowViewModel From(Rule rule) => new()
    {
        Name = rule.Name,
        Description = rule.Description ?? "",
        MinAmount = rule.MinAmount?.ToString(CultureInfo.InvariantCulture) ?? "",
        MaxAmount = rule.MaxAmount?.ToString(CultureInfo.InvariantCulture) ?? "",
        Bank = rule.Bank ?? "",
        Account = rule.Account,
        NewDescription = rule.NewDescription ?? "",
    };

    /// <summary>The rule this row describes. Amount text that isn't a number is reported in <paramref name="errors"/>.</summary>
    public Rule ToRule(List<string> errors)
    {
        return new Rule
        {
            Name = Name.Trim(),
            Description = Blank(Description),
            MinAmount = ParseAmount(MinAmount, "min amount", errors),
            MaxAmount = ParseAmount(MaxAmount, "max amount", errors),
            Bank = Blank(Bank),
            Account = Account.Trim(),
            NewDescription = Blank(NewDescription),
        };
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static decimal? ParseAmount(string text, string label, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)) return value;
        errors.Add($"{label} '{text.Trim()}' is not a number");
        return null;
    }
}

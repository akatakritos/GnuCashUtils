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

    /// <summary>The rule in plain English, shown in the table: "when description matches QT and amount ≤ 10 then set account to X".</summary>
    [ObservableAsProperty] public partial string Summary { get; }

    public RuleRowViewModel()
    {
        _summaryHelper = this.WhenAnyValue(x => x.Description, x => x.MinAmount, x => x.MaxAmount, x => x.Bank,
                x => x.Account, x => x.NewDescription, Describe)
            .ToProperty(this, x => x.Summary, initialValue: Describe("", "", "", "", "", ""));
    }

    private static string Describe(string description, string min, string max, string bank, string account, string newDescription)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(description)) parts.Add($"description matches {description.Trim()}");
        min = min.Trim();
        max = max.Trim();
        if (min.Length > 0 && max.Length > 0) parts.Add($"amount is between {min} and {max}");
        else if (min.Length > 0) parts.Add($"amount ≥ {min}");
        else if (max.Length > 0) parts.Add($"amount ≤ {max}");
        if (!string.IsNullOrWhiteSpace(bank)) parts.Add($"bank is {bank.Trim()}");

        var when = parts.Count == 0 ? "(no conditions)" : string.Join(" and ", parts);
        var then = $"set account to {(string.IsNullOrWhiteSpace(account) ? "(no account)" : account.Trim())}";
        if (!string.IsNullOrWhiteSpace(newDescription)) then += $" and description to {newDescription.Trim()}";
        return $"when {when} then {then}";
    }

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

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
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Description)) parts.Add($"description matches {Description.Trim()}");
            var min = MinAmount.Trim();
            var max = MaxAmount.Trim();
            if (min.Length > 0 && max.Length > 0) parts.Add($"amount is between {min} and {max}");
            else if (min.Length > 0) parts.Add($"amount ≥ {min}");
            else if (max.Length > 0) parts.Add($"amount ≤ {max}");
            if (!string.IsNullOrWhiteSpace(Bank)) parts.Add($"bank is {Bank.Trim()}");

            var when = parts.Count == 0 ? "(no conditions)" : string.Join(" and ", parts);
            var account = string.IsNullOrWhiteSpace(Account) ? "(no account)" : Account.Trim();
            var then = $"set account to {account}";
            if (!string.IsNullOrWhiteSpace(NewDescription)) then += $" and description to {NewDescription.Trim()}";
            return $"when {when} then {then}";
        }
    }

    public RuleRowViewModel()
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(Summary) or nameof(Problems) or nameof(Name)))
                this.RaisePropertyChanged(nameof(Summary));
        };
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

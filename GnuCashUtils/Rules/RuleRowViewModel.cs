using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using ReactiveUI.SourceGenerators;
using ReactiveUI.Validation.Reactive.Extensions;
using ReactiveUI.Validation.Reactive.Helpers;

namespace GnuCashUtils.Rules;

/// <summary>What a row needs to know about the rest of the editor to validate itself.</summary>
public sealed class RuleRowContext(IReadOnlyCollection<string> bankNames)
{
    public IReadOnlyCollection<string> BankNames { get; } = bankNames;

    /// <summary>Full names in the chart of accounts. Empty until they have loaded, which skips the check.</summary>
    public BehaviorSubject<IReadOnlySet<string>> AccountNames { get; } = new(new HashSet<string>());

    /// <summary>Emits when any row is added, removed or renamed, so name uniqueness is re-checked.</summary>
    public Subject<Unit> NamesChanged { get; } = new();

    /// <summary>Set by the editor: true when no other row has this row's name.</summary>
    public Func<RuleRowViewModel, bool> IsNameUnique { get; set; } = _ => true;
}

/// <summary>
/// One rule in the editor. Amounts are text so a half-typed number doesn't lose the edit. Validation is declared once
/// in the constructor with ReactiveUI.Validation: <c>ValidationContext.IsValid</c> and <see cref="Problems"/> follow along.
/// </summary>
public partial class RuleRowViewModel : ReactiveValidationObject
{
    [Reactive] public partial string Name { get; set; } = "";
    [Reactive] public partial string Description { get; set; } = "";
    [Reactive] public partial string MinAmount { get; set; } = "";
    [Reactive] public partial string MaxAmount { get; set; } = "";
    [Reactive] public partial string Bank { get; set; } = "";
    [Reactive] public partial string Account { get; set; } = "";
    [Reactive] public partial string NewDescription { get; set; } = "";

    /// <summary>The rule in plain English, shown in the table: "when description matches QT and amount ≤ 10 then set account to X".</summary>
    [ObservableAsProperty] public partial string Summary { get; }

    /// <summary>Everything wrong with this row, on one line. Empty when the row is valid.</summary>
    [ObservableAsProperty] public partial string Problems { get; }

    public RuleRowViewModel(RuleRowContext? context = null)
    {
        context ??= new RuleRowContext([]);

        _summaryHelper = this.WhenAnyValue(x => x.Description, x => x.MinAmount, x => x.MaxAmount, x => x.Bank,
                x => x.Account, x => x.NewDescription, Describe)
            .ToProperty(this, x => x.Summary, initialValue: Describe("", "", "", "", "", ""));

        // ---- validation ----

        this.ValidationRule(x => x.Name, name => !string.IsNullOrWhiteSpace(name), "needs a name");
        this.ValidationRule(x => x.Name,
            this.WhenAnyValue(x => x.Name).CombineLatest(context.NamesChanged.StartWith(Unit.Default), (_, _) => context.IsNameUnique(this)),
            "the name is used by another rule");

        this.ValidationRule(x => x.Description, IsValidRegex,
            description => $"description '{description!.Trim()}' is not a valid regex");

        this.ValidationRule(x => x.MinAmount, IsBlankOrNumber, min => $"min amount '{min!.Trim()}' is not a number");
        this.ValidationRule(x => x.MaxAmount, IsBlankOrNumber, max => $"max amount '{max!.Trim()}' is not a number");
        this.ValidationRule(
            this.WhenAnyValue(x => x.MinAmount, x => x.MaxAmount, (min, max) => !(ParseAmount(min) is { } lo && ParseAmount(max) is { } hi && lo > hi)),
            "min amount is more than max amount");

        this.ValidationRule(x => x.Bank, bank => string.IsNullOrWhiteSpace(bank) || context.BankNames.Contains(bank.Trim(), StringComparer.OrdinalIgnoreCase),
            bank => $"unknown bank '{bank!.Trim()}' (not in config.yml banks)");

        this.ValidationRule(x => x.Account, account => !string.IsNullOrWhiteSpace(account), "needs an account");
        this.ValidationRule(x => x.Account,
            this.WhenAnyValue(x => x.Account).CombineLatest(context.AccountNames, (account, known) => (Account: account.Trim(), Known: known)),
            x => x.Account.Length == 0 || x.Known.Count == 0 || x.Known.Contains(x.Account),
            x => $"account '{x.Account}' is not in the chart of accounts");

        this.ValidationRule(
            this.WhenAnyValue(x => x.Description, x => x.MinAmount, x => x.MaxAmount, x => x.Bank,
                (description, min, max, bank) => new[] { description, min, max, bank }.Any(t => !string.IsNullOrWhiteSpace(t))),
            "needs at least one condition (description, amount or bank), otherwise it matches every row");

        _problemsHelper = ValidationContext.ValidationStatusChange
            .Select(state => state.Text.ToSingleLine("; "))
            .ToProperty(this, x => x.Problems, initialValue: "");
    }

    public static RuleRowViewModel From(Rule rule, RuleRowContext? context = null) => new(context)
    {
        Name = rule.Name,
        Description = rule.Description ?? "",
        MinAmount = rule.MinAmount?.ToString(CultureInfo.InvariantCulture) ?? "",
        MaxAmount = rule.MaxAmount?.ToString(CultureInfo.InvariantCulture) ?? "",
        Bank = rule.Bank ?? "",
        Account = rule.Account,
        NewDescription = rule.NewDescription ?? "",
    };

    /// <summary>The rule this row describes. Only meaningful while the row is valid (a bad number reads as blank).</summary>
    public Rule ToRule() => new()
    {
        Name = Name.Trim(),
        Description = Blank(Description),
        MinAmount = ParseAmount(MinAmount),
        MaxAmount = ParseAmount(MaxAmount),
        Bank = Blank(Bank),
        Account = Account.Trim(),
        NewDescription = Blank(NewDescription),
    };

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static decimal? ParseAmount(string text) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool IsBlankOrNumber(string? text) => string.IsNullOrWhiteSpace(text) || ParseAmount(text) is not null;

    private static bool IsValidRegex(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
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
}

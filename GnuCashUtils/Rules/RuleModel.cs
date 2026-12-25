using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GnuCashUtils.Rules;

/// <summary>
/// One categorization rule: when <see cref="When"/> matches a row, the <see cref="Then"/> actions run in order.
/// </summary>
public sealed record Rule(
    string Name,
    Condition When,
    IReadOnlyList<RuleAction> Then,
    string? Note = null,
    bool Enabled = true,
    bool Stop = true);

/// <summary>
/// What a condition gets to look at. <see cref="Amount"/> is normalized by the bank's sign convention:
/// positive means money spent (the category side of the transaction is debited), negative means money received.
/// <see cref="Description"/> is the current description, i.e. already cleaned by earlier non-stopping rules.
/// </summary>
public sealed record RowContext(string Description, decimal Amount, string? Bank);

/// <summary>
/// The mutable per-row result that actions modify. Single-valued fields are overwritten by later actions; tags accumulate.
/// </summary>
public sealed class RowResult
{
    public RowResult(string description) => Description = description;

    public string? Account { get; set; }
    public string Description { get; set; }
    public string? Memo { get; set; }
    public List<string> Tags { get; } = [];
    public bool Ignore { get; set; }

    /// <summary>The rules that fired, in order, and what each did.</summary>
    public List<RuleTraceEntry> Trace { get; } = [];

    /// <summary>"Rule: a, b" style label, or null when no rule fired.</summary>
    public string? RuleLabel => Trace.Count == 0 ? null : "Rule: " + string.Join(", ", Trace.Select(t => t.RuleName));
}

public sealed record RuleTraceEntry(string RuleName, IReadOnlyList<string> Changes);

public enum ProblemSeverity
{
    Warning,
    Error
}

public sealed record RuleProblem(ProblemSeverity Severity, string? Rule, string Message)
{
    public static RuleProblem Error(string? rule, string message) => new(ProblemSeverity.Error, rule, message);
    public static RuleProblem Warning(string? rule, string message) => new(ProblemSeverity.Warning, rule, message);

    public override string ToString()
    {
        var prefix = Severity == ProblemSeverity.Warning ? "warning: " : "";
        return Rule is null ? $"{prefix}{Message}" : $"{prefix}rule '{Rule}': {Message}";
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Conditions
// ---------------------------------------------------------------------------------------------------------------

public abstract record Condition;

/// <summary>A condition on a single field. Each leaf type owns its YAML <c>type</c>.</summary>
public abstract record Leaf : Condition
{
    public abstract string Key { get; }

    /// <summary>
    /// Builds the predicate once per rules load (regexes are built here, not per row). Pass <paramref name="optimize"/>
    /// false for throwaway evaluation, such as the editor re-running as you type: regex compilation to IL costs more
    /// than it saves on a handful of rows.
    /// </summary>
    public abstract Func<RowContext, bool> Compile(bool optimize = true);

    /// <summary>Problems with this condition's values, as plain messages.</summary>
    public virtual IEnumerable<string> Validate(IReadOnlyCollection<string> knownBanks) => [];
}

public sealed record DescriptionCondition(string Pattern) : Leaf
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    public override string Key => "description";

    public override Func<RowContext, bool> Compile(bool optimize = true)
    {
        var options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (optimize) options |= RegexOptions.Compiled;
        var regex = new Regex(Pattern, options, MatchTimeout);
        return ctx =>
        {
            try
            {
                return regex.IsMatch(ctx.Description);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        };
    }

    public override IEnumerable<string> Validate(IReadOnlyCollection<string> knownBanks)
    {
        string? error = null;
        try
        {
            _ = new Regex(Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
        }

        if (error is not null) yield return $"description '{Pattern}' is not a valid regex: {error}";
    }
}

/// <summary>A comparison of the (sign-normalized) amount. One subclass per comparison.</summary>
public abstract record AmountCondition : Leaf
{
    public abstract bool Matches(decimal amount);

    public override Func<RowContext, bool> Compile(bool optimize = true) => ctx => Matches(ctx.Amount);
}

public sealed record AmountLessThan(decimal Value) : AmountCondition
{
    public override string Key => "amount_lt";
    public override bool Matches(decimal amount) => amount < Value;
}

public sealed record AmountAtMost(decimal Value) : AmountCondition
{
    public override string Key => "amount_lte";
    public override bool Matches(decimal amount) => amount <= Value;
}

public sealed record AmountGreaterThan(decimal Value) : AmountCondition
{
    public override string Key => "amount_gt";
    public override bool Matches(decimal amount) => amount > Value;
}

public sealed record AmountAtLeast(decimal Value) : AmountCondition
{
    public override string Key => "amount_gte";
    public override bool Matches(decimal amount) => amount >= Value;
}

public sealed record AmountEquals(decimal Value) : AmountCondition
{
    public override string Key => "amount_eq";
    public override bool Matches(decimal amount) => amount == Value;
}

public sealed record AmountBetween(decimal Min, decimal Max) : AmountCondition
{
    public override string Key => "amount_between";
    public override bool Matches(decimal amount) => amount >= Min && amount <= Max;

    public override IEnumerable<string> Validate(IReadOnlyCollection<string> knownBanks)
    {
        if (Min > Max) yield return $"amount between [{Min}, {Max}] has its bounds reversed";
    }
}

public sealed record BankCondition(IReadOnlyList<string> Banks) : Leaf
{
    public override string Key => "bank";

    public override Func<RowContext, bool> Compile(bool optimize = true)
    {
        var banks = Banks.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ctx => ctx.Bank is not null && banks.Contains(ctx.Bank);
    }

    public override IEnumerable<string> Validate(IReadOnlyCollection<string> knownBanks)
    {
        if (Banks.Count == 0) yield return "bank needs at least one bank name";
        foreach (var bank in Banks.Where(b => !knownBanks.Contains(b, StringComparer.OrdinalIgnoreCase)))
            yield return $"unknown bank '{bank}' (not in config.yml banks)";
    }
}

public sealed record AllCondition(IReadOnlyList<Condition> Conditions) : Condition;

public sealed record AnyCondition(IReadOnlyList<Condition> Conditions) : Condition;

public sealed record NotCondition(Condition Inner) : Condition;

// ---------------------------------------------------------------------------------------------------------------
// Actions
// ---------------------------------------------------------------------------------------------------------------

public abstract record RuleAction
{
    public abstract string Key { get; }
    public abstract void Apply(RowResult result);

    /// <summary>Human readable description of the change, used in the trace.</summary>
    public abstract string Describe();
}

public sealed record SetAccountAction(string Account) : RuleAction
{
    public override string Key => "set_account";
    public override void Apply(RowResult result) => result.Account = Account;
    public override string Describe() => $"account → {Account}";
}

public sealed record SetDescriptionAction(string Description) : RuleAction
{
    public override string Key => "set_description";
    public override void Apply(RowResult result) => result.Description = Description;
    public override string Describe() => $"description → {Description}";
}

public sealed record SetMemoAction(string Memo) : RuleAction
{
    public override string Key => "set_memo";
    public override void Apply(RowResult result) => result.Memo = Memo;
    public override string Describe() => $"memo → {Memo}";
}

public sealed record AddTagAction(string Tag) : RuleAction
{
    public override string Key => "add_tag";

    public override void Apply(RowResult result)
    {
        if (!result.Tags.Contains(Tag)) result.Tags.Add(Tag);
    }

    public override string Describe() => $"tag + {Tag}";
}

public sealed record IgnoreAction(bool Ignore) : RuleAction
{
    public override string Key => "ignore";
    public override void Apply(RowResult result) => result.Ignore = Ignore;
    public override string Describe() => Ignore ? "ignore" : "don't ignore";
}

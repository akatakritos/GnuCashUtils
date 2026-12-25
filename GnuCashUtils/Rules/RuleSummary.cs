using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GnuCashUtils.Rules;

/// <summary>One-line, human readable renderings of conditions and actions, for lists and traces.</summary>
public static class RuleSummary
{
    public static string Describe(Condition condition) => Describe(condition, nested: false);

    public static string DescribeActions(IEnumerable<RuleAction> actions)
    {
        var text = string.Join("; ", actions.Select(a => a.Describe()));
        return text.Length == 0 ? "(no actions)" : text;
    }

    private static string Describe(Condition condition, bool nested)
    {
        switch (condition)
        {
            case DescriptionCondition d:
                return $"description ~ /{d.Pattern}/";
            case AmountLessThan a:
                return $"amount < {Num(a.Value)}";
            case AmountAtMost a:
                return $"amount ≤ {Num(a.Value)}";
            case AmountGreaterThan a:
                return $"amount > {Num(a.Value)}";
            case AmountAtLeast a:
                return $"amount ≥ {Num(a.Value)}";
            case AmountEquals a:
                return $"amount = {Num(a.Value)}";
            case AmountBetween a:
                return $"amount between {Num(a.Min)} and {Num(a.Max)}";
            case BankCondition bank:
                return bank.Banks.Count == 1 ? $"bank = {bank.Banks[0]}" : $"bank in {string.Join(", ", bank.Banks)}";
            case AllCondition { Conditions.Count: 0 }:
                return "(no conditions)";
            case AllCondition all:
                return Wrap(string.Join(" AND ", all.Conditions.Select(c => Describe(c, true))), nested && all.Conditions.Count > 1);
            case AnyCondition { Conditions.Count: 0 }:
                return "any of nothing";
            case AnyCondition any:
                return Wrap(string.Join(" OR ", any.Conditions.Select(c => Describe(c, true))), nested && any.Conditions.Count > 1);
            case NotCondition not:
                return $"NOT {Describe(not.Inner, true)}";
            default:
                return condition.GetType().Name;
        }
    }

    private static string Wrap(string text, bool parenthesize) => parenthesize ? $"({text})" : text;

    private static string Num(decimal d) => d.ToString(CultureInfo.InvariantCulture);
}

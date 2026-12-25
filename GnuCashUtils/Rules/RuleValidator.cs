using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Rules;

/// <summary>
/// Semantic checks on parsed rules. Never throws; returns every problem found.
/// (Parse-level problems such as unknown keys come from <see cref="RuleYaml.Parse"/>. Whether accounts exist in the
/// chart of accounts is checked by the categorization screen, which has the account list.)
/// </summary>
public static class RuleValidator
{
    public static List<RuleProblem> Validate(IReadOnlyList<Rule> rules, IReadOnlyCollection<string> knownBanks)
    {
        var problems = new List<RuleProblem>();

        foreach (var dup in rules.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add(RuleProblem.Error(dup.First().Name, $"name is used by {dup.Count()} rules; rule names must be unique"));

        foreach (var rule in rules)
        {
            ValidateCondition(rule.When, rule.Name, knownBanks, problems, isRoot: true);

            if (rule.Then.Count == 0)
                problems.Add(RuleProblem.Error(rule.Name, "'then' needs at least one action"));
            else if (rule.Stop && !rule.Then.Any(a => a is SetAccountAction or IgnoreAction { Ignore: true }))
                problems.Add(RuleProblem.Error(rule.Name,
                    "needs a 'set_account' (or 'ignore: true') action; use 'stop: false' for rules that only normalize"));
        }

        return problems;
    }

    private static void ValidateCondition(Condition condition, string rule, IReadOnlyCollection<string> banks,
        List<RuleProblem> problems, bool isRoot = false)
    {
        switch (condition)
        {
            case Leaf leaf:
                problems.AddRange(leaf.Validate(banks).Select(m => RuleProblem.Error(rule, m)));
                break;
            case AllCondition { Conditions.Count: 0 }:
                problems.Add(RuleProblem.Error(rule, isRoot ? "'when' must not be empty" : "'all' needs at least one condition"));
                break;
            case AnyCondition { Conditions.Count: 0 }:
                problems.Add(RuleProblem.Error(rule, "'any' needs at least one condition"));
                break;
            case AllCondition all:
                foreach (var c in all.Conditions) ValidateCondition(c, rule, banks, problems);
                break;
            case AnyCondition any:
                foreach (var c in any.Conditions) ValidateCondition(c, rule, banks, problems);
                break;
            case NotCondition not:
                ValidateCondition(not.Inner, rule, banks, problems);
                break;
        }
    }
}

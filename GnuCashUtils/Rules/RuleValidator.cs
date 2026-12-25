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

        problems.AddRange(FindShadowedRules(rules));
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

    // ---- shadowing (best effort, warnings only) ----

    private static IEnumerable<RuleProblem> FindShadowedRules(IReadOnlyList<Rule> rules)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var later = rules[i];
            if (!later.Enabled) continue;
            for (var j = 0; j < i; j++)
            {
                var earlier = rules[j];
                if (!earlier.Enabled || !earlier.Stop) continue;
                if (Implies(later.When, earlier.When))
                {
                    yield return RuleProblem.Warning(later.Name,
                        $"can never fire: earlier rule '{earlier.Name}' matches everything it does and stops evaluation");
                    break;
                }
            }
        }
    }

    /// <summary>
    /// True when every row matching <paramref name="b"/> certainly matches <paramref name="a"/>. Conservative: false when unsure.
    /// </summary>
    internal static bool Implies(Condition b, Condition a)
    {
        if (b.Equals(a) || EquivalentLeaf(b, a)) return true;

        // a is a conjunction: b must imply every part
        if (a is AllCondition aAll) return aAll.Conditions.All(part => Implies(b, part));

        // b is a disjunction: every branch must imply a
        if (b is AnyCondition bAny) return bAny.Conditions.Count > 0 && bAny.Conditions.All(branch => Implies(branch, a));

        // a is a disjunction: one branch being implied is enough
        if (a is AnyCondition aAny && aAny.Conditions.Any(branch => Implies(b, branch))) return true;

        // b is a conjunction: any one of its parts implying a is enough
        if (b is AllCondition bAll) return bAll.Conditions.Any(part => Implies(part, a));

        return false;
    }

    private static bool EquivalentLeaf(Condition b, Condition a) => (b, a) switch
    {
        (DescriptionCondition x, DescriptionCondition y) => string.Equals(x.Pattern, y.Pattern, StringComparison.OrdinalIgnoreCase),
        (AmountCondition x, AmountCondition y) => Interval.From(x).IsSubsetOf(Interval.From(y)),
        (BankCondition x, BankCondition y) => x.Banks.All(bank => y.Banks.Contains(bank, StringComparer.OrdinalIgnoreCase)),
        _ => false,
    };

    /// <summary>The set of amounts an AmountCondition accepts, as a single interval.</summary>
    private readonly record struct Interval(decimal? Lo, bool LoIncl, decimal? Hi, bool HiIncl)
    {
        public static Interval From(AmountCondition c)
        {
            decimal? lo = null, hi = null;
            var loIncl = true;
            var hiIncl = true;

            void RaiseLo(decimal v, bool incl)
            {
                if (lo is null || v > lo || (v == lo && !incl)) { lo = v; loIncl = incl; }
            }

            void LowerHi(decimal v, bool incl)
            {
                if (hi is null || v < hi || (v == hi && !incl)) { hi = v; hiIncl = incl; }
            }

            if (c.Gt is { } gt) RaiseLo(gt, false);
            if (c.Gte is { } gte) RaiseLo(gte, true);
            if (c.Lt is { } lt) LowerHi(lt, false);
            if (c.Lte is { } lte) LowerHi(lte, true);
            if (c.Eq is { } eq) { RaiseLo(eq, true); LowerHi(eq, true); }
            if (c.Between is { } b) { RaiseLo(b.Min, true); LowerHi(b.Max, true); }
            return new Interval(lo, loIncl, hi, hiIncl);
        }

        public bool IsSubsetOf(Interval outer)
        {
            if (outer.Lo is { } outerLo)
            {
                if (Lo is not { } lo) return false;
                if (lo < outerLo) return false;
                if (lo == outerLo && LoIncl && !outer.LoIncl) return false;
            }

            if (outer.Hi is { } outerHi)
            {
                if (Hi is not { } hi) return false;
                if (hi > outerHi) return false;
                if (hi == outerHi && HiIncl && !outer.HiIncl) return false;
            }

            return true;
        }
    }
}

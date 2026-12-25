using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Rules;

public enum RuleOutcomeKind
{
    Fired,
    NoMatch,
    Disabled,
    NotReached
}

public sealed record RuleOutcome(string RuleName, RuleOutcomeKind Kind, string Detail);

public sealed record RuleExplanation(RowResult Result, IReadOnlyList<RuleOutcome> Outcomes);

/// <summary>
/// Rules compiled once (regexes built, predicates composed) so they can be evaluated cheaply for every row.
/// Compile only rules that passed validation: a bad regex throws here.
/// </summary>
public sealed class CompiledRules
{
    public static readonly CompiledRules Empty = new([]);

    private sealed record Entry(Rule Rule, Func<RowContext, bool> Matches, IReadOnlyList<(string Summary, Func<RowContext, bool> Test)> Parts);

    private readonly List<Entry> _entries;

    private CompiledRules(List<Entry> entries) => _entries = entries;

    /// <param name="optimize">False skips regex compilation to IL; use it for throwaway evaluation while editing.</param>
    public static CompiledRules Compile(IEnumerable<Rule> rules, bool optimize = true) =>
        new(rules.Select(r => new Entry(r, CompileCondition(r.When, optimize), CompileParts(r.When, optimize))).ToList());

    // The top-level pieces of a rule's condition, so a trace can say which one failed
    private static IReadOnlyList<(string, Func<RowContext, bool>)> CompileParts(Condition when, bool optimize)
    {
        var conditions = when is AllCondition all ? all.Conditions : [when];
        return conditions.Select(c => (RuleSummary.Describe(c), CompileCondition(c, optimize))).ToList();
    }

    /// <summary>
    /// Runs the rules top to bottom. A matching rule applies its actions; if it has <c>stop</c> set (the default)
    /// evaluation ends, otherwise the next rule sees the modified description.
    /// </summary>
    /// <param name="amount">Amount normalized by sign convention: positive = money spent, negative = money received.</param>
    public RowResult Evaluate(string description, decimal amount, string? bank) =>
        Explain(description, amount, bank).Result;

    /// <summary>
    /// Same as <see cref="Evaluate"/>, but also reports what happened to every rule: fired, didn't match (and which
    /// condition failed), disabled, or never reached because an earlier rule stopped evaluation.
    /// </summary>
    public RuleExplanation Explain(string description, decimal amount, string? bank)
    {
        var result = new RowResult(description);
        var outcomes = new List<RuleOutcome>();
        string? stoppedBy = null;

        foreach (var entry in _entries)
        {
            var rule = entry.Rule;
            if (stoppedBy is not null)
            {
                outcomes.Add(new RuleOutcome(rule.Name, RuleOutcomeKind.NotReached, $"evaluation already stopped by '{stoppedBy}'"));
                continue;
            }

            if (!rule.Enabled)
            {
                outcomes.Add(new RuleOutcome(rule.Name, RuleOutcomeKind.Disabled, "rule is disabled"));
                continue;
            }

            var context = new RowContext(result.Description, amount, bank);
            if (!entry.Matches(context))
            {
                var failed = entry.Parts.FirstOrDefault(p => !p.Test(context)).Summary;
                outcomes.Add(new RuleOutcome(rule.Name, RuleOutcomeKind.NoMatch,
                    failed is null ? "conditions did not match" : $"did not match: {failed}"));
                continue;
            }

            var changes = new List<string>();
            foreach (var action in rule.Then)
            {
                action.Apply(result);
                changes.Add(action.Describe());
            }

            result.Trace.Add(new RuleTraceEntry(rule.Name, changes));
            outcomes.Add(new RuleOutcome(rule.Name, RuleOutcomeKind.Fired,
                (rule.Stop ? "matched, stops evaluation: " : "matched, evaluation continues: ") + string.Join("; ", changes)));
            if (rule.Stop) stoppedBy = rule.Name;
        }

        return new RuleExplanation(result, outcomes);
    }

    private static Func<RowContext, bool> CompileCondition(Condition condition, bool optimize)
    {
        switch (condition)
        {
            case Leaf leaf:
                return leaf.Compile(optimize);
            case NotCondition not:
                var inner = CompileCondition(not.Inner, optimize);
                return ctx => !inner(ctx);
            case AllCondition all:
                var allParts = all.Conditions.Select(c => CompileCondition(c, optimize)).ToArray();
                return ctx => allParts.All(p => p(ctx));
            case AnyCondition any:
                var anyParts = any.Conditions.Select(c => CompileCondition(c, optimize)).ToArray();
                return ctx => anyParts.Any(p => p(ctx));
            default:
                throw new ArgumentException($"Unsupported condition {condition.GetType().Name}");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Rules;

/// <summary>
/// Rules compiled once (regexes built, predicates composed) so they can be evaluated cheaply for every row.
/// Compile only rules that passed validation: a bad regex throws here.
/// </summary>
public sealed class CompiledRules
{
    public static readonly CompiledRules Empty = new([]);

    private sealed record Entry(Rule Rule, Func<RowContext, bool> Matches);

    private readonly List<Entry> _entries;

    private CompiledRules(List<Entry> entries) => _entries = entries;

    public static CompiledRules Compile(IEnumerable<Rule> rules) =>
        new(rules.Select(r => new Entry(r, CompileCondition(r.When))).ToList());

    /// <summary>
    /// Runs the rules top to bottom. A matching rule applies its actions; if it has <c>stop</c> set (the default)
    /// evaluation ends, otherwise the next rule sees the modified description.
    /// </summary>
    /// <param name="amount">Amount normalized by sign convention: positive = money spent, negative = money received.</param>
    public RowResult Evaluate(string description, decimal amount, string? bank)
    {
        var result = new RowResult(description);
        foreach (var entry in _entries)
        {
            if (!entry.Rule.Enabled) continue;
            if (!entry.Matches(new RowContext(result.Description, amount, bank))) continue;

            var changes = new List<string>();
            foreach (var action in entry.Rule.Then)
            {
                action.Apply(result);
                changes.Add(action.Describe());
            }

            result.Trace.Add(new RuleTraceEntry(entry.Rule.Name, changes));
            if (entry.Rule.Stop) break;
        }

        return result;
    }

    private static Func<RowContext, bool> CompileCondition(Condition condition)
    {
        switch (condition)
        {
            case Leaf leaf:
                return leaf.Compile();
            case NotCondition not:
                var inner = CompileCondition(not.Inner);
                return ctx => !inner(ctx);
            case AllCondition all:
                var allParts = all.Conditions.Select(CompileCondition).ToArray();
                return ctx => allParts.All(p => p(ctx));
            case AnyCondition any:
                var anyParts = any.Conditions.Select(CompileCondition).ToArray();
                return ctx => anyParts.Any(p => p(ctx));
            default:
                throw new ArgumentException($"Unsupported condition {condition.GetType().Name}");
        }
    }
}

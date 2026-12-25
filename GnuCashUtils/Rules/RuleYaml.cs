using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace GnuCashUtils.Rules;

public sealed record RuleParseResult(IReadOnlyList<Rule> Rules, IReadOnlyList<RuleProblem> Problems)
{
    public bool HasErrors => Problems.Any(p => p.Severity == ProblemSeverity.Error);
}

/// <summary>
/// The single place that knows the rules.yml vocabulary. To add a condition leaf or an action: write the record in
/// RuleModel.cs and add one line to <see cref="Leaves"/> or <see cref="Actions"/>.
/// </summary>
public static class RuleVocabulary
{
    internal sealed record LeafSpec(
        string Key,
        Func<YamlNode, ParseContext, Condition?> Read,
        Func<Leaf, YamlNode> Write);

    internal sealed record ActionSpec(
        string Key,
        Func<YamlNode, ParseContext, RuleAction?> Read,
        Func<RuleAction, YamlNode> Write);

    internal static readonly IReadOnlyList<LeafSpec> Leaves =
    [
        new("description", ReadDescription, l => Scalar(((DescriptionCondition)l).Pattern)),
        new("amount", ReadAmount, l => WriteAmount((AmountCondition)l)),
        new("bank", ReadBank, l => WriteBank((BankCondition)l)),
    ];

    internal static readonly IReadOnlyList<ActionSpec> Actions =
    [
        new("set_account", (n, c) => ReadText(n, c, "set_account", s => new SetAccountAction(s)), a => Scalar(((SetAccountAction)a).Account)),
        new("set_description", (n, c) => ReadText(n, c, "set_description", s => new SetDescriptionAction(s)), a => Scalar(((SetDescriptionAction)a).Description)),
        new("set_memo", (n, c) => ReadText(n, c, "set_memo", s => new SetMemoAction(s)), a => Scalar(((SetMemoAction)a).Memo)),
        new("add_tag", (n, c) => ReadText(n, c, "add_tag", s => new AddTagAction(s)), a => Scalar(((AddTagAction)a).Tag)),
        new("ignore", ReadIgnore, a => Scalar(((IgnoreAction)a).Ignore ? "true" : "false")),
    ];

    internal static readonly string[] Combinators = ["all", "any", "not"];

    // ---- readers ----

    private static Condition? ReadDescription(YamlNode node, ParseContext ctx)
    {
        if (node is YamlScalarNode { Value: { Length: > 0 } pattern }) return new DescriptionCondition(pattern);
        ctx.Error("'description' must be a non-empty regex string");
        return null;
    }

    private static Condition? ReadAmount(YamlNode node, ParseContext ctx)
    {
        if (node is YamlScalarNode)
        {
            // Shorthand: `amount: 5` means eq
            return TryDecimal(node, ctx, "amount") is { } eq ? new AmountCondition(Eq: eq) : null;
        }

        if (node is not YamlMappingNode map)
        {
            ctx.Error("'amount' must be a number or a map of operators (lt, lte, gt, gte, eq, between)");
            return null;
        }

        decimal? lt = null, lte = null, gt = null, gte = null, eq2 = null;
        (decimal, decimal)? between = null;
        var ok = true;
        foreach (var (keyNode, valueNode) in map.Children)
        {
            var op = (keyNode as YamlScalarNode)?.Value ?? "";
            switch (op)
            {
                case "lt": ok &= Assign(valueNode, ctx, "amount.lt", ref lt); break;
                case "lte": ok &= Assign(valueNode, ctx, "amount.lte", ref lte); break;
                case "gt": ok &= Assign(valueNode, ctx, "amount.gt", ref gt); break;
                case "gte": ok &= Assign(valueNode, ctx, "amount.gte", ref gte); break;
                case "eq": ok &= Assign(valueNode, ctx, "amount.eq", ref eq2); break;
                case "between":
                    if (valueNode is YamlSequenceNode { Children.Count: 2 } seq
                        && TryDecimal(seq.Children[0], ctx, "amount.between") is { } a
                        && TryDecimal(seq.Children[1], ctx, "amount.between") is { } b)
                        between = (a, b);
                    else
                    {
                        ctx.Error("'amount.between' must be a list of two numbers, e.g. [10, 50]");
                        ok = false;
                    }

                    break;
                default:
                    ctx.Error($"unknown amount operator '{op}' (expected lt, lte, gt, gte, eq, between)");
                    ok = false;
                    break;
            }
        }

        return ok ? new AmountCondition(lt, lte, gt, gte, eq2, between) : null;
    }

    private static bool Assign(YamlNode node, ParseContext ctx, string what, ref decimal? target)
    {
        var value = TryDecimal(node, ctx, what);
        target = value;
        return value is not null;
    }

    private static decimal? TryDecimal(YamlNode node, ParseContext ctx, string what)
    {
        if (node is YamlScalarNode { Value: { } text }
            && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            return value;
        ctx.Error($"'{what}' must be a number");
        return null;
    }

    private static Condition? ReadBank(YamlNode node, ParseContext ctx)
    {
        switch (node)
        {
            case YamlScalarNode { Value: { Length: > 0 } name }:
                return new BankCondition([name]);
            case YamlSequenceNode seq when seq.Children.All(c => c is YamlScalarNode { Value: { Length: > 0 } }):
                return new BankCondition(seq.Children.Select(c => ((YamlScalarNode)c).Value!).ToList());
            default:
                ctx.Error("'bank' must be a bank name or a list of bank names");
                return null;
        }
    }

    private static RuleAction? ReadText(YamlNode node, ParseContext ctx, string key, Func<string, RuleAction> make)
    {
        if (node is YamlScalarNode { Value: { Length: > 0 } text }) return make(text);
        ctx.Error($"'{key}' needs a non-empty text value");
        return null;
    }

    private static RuleAction? ReadIgnore(YamlNode node, ParseContext ctx)
    {
        if (node is YamlScalarNode { Value: { } text } && bool.TryParse(text, out var value)) return new IgnoreAction(value);
        ctx.Error("'ignore' must be true or false");
        return null;
    }

    // ---- writers ----

    private static YamlScalarNode Scalar(string value) => new(value);

    private static YamlNode WriteAmount(AmountCondition a)
    {
        var map = new YamlMappingNode();
        void Add(string op, decimal? v)
        {
            if (v is { } d) map.Add(op, FormatDecimal(d));
        }

        Add("lt", a.Lt);
        Add("lte", a.Lte);
        Add("gt", a.Gt);
        Add("gte", a.Gte);
        Add("eq", a.Eq);
        if (a.Between is { } b)
        {
            map.Add("between", new YamlSequenceNode(Scalar(FormatDecimal(b.Min)), Scalar(FormatDecimal(b.Max)))
            {
                Style = SequenceStyle.Flow
            });
        }

        return map;
    }

    private static YamlNode WriteBank(BankCondition b) =>
        b.Banks.Count == 1 ? Scalar(b.Banks[0]) : new YamlSequenceNode(b.Banks.Select(n => (YamlNode)Scalar(n)));

    internal static string FormatDecimal(decimal d) => d.ToString(CultureInfo.InvariantCulture);
}

internal sealed class ParseContext
{
    private readonly List<RuleProblem> _problems;
    public string? RuleName { get; set; }

    public ParseContext(List<RuleProblem> problems) => _problems = problems;

    public void Error(string message) => _problems.Add(RuleProblem.Error(RuleName, message));
}

/// <summary>
/// Reads and writes rules.yml. Parsing never throws: problems are returned. Unknown keys, operators and actions are errors.
/// </summary>
public static class RuleYaml
{
    private static readonly string[] RuleKeys = ["name", "note", "enabled", "stop", "when", "then"];

    public static RuleParseResult Parse(string yaml)
    {
        var problems = new List<RuleProblem>();
        var rules = new List<Rule>();

        YamlStream stream;
        try
        {
            stream = new YamlStream();
            stream.Load(new StringReader(yaml));
        }
        catch (Exception ex) when (ex is YamlException or ArgumentException)
        {
            var message = ex is YamlException { Start: var start } ye
                ? $"Malformed YAML at line {start.Line}, column {start.Column}: {ye.Message}"
                : $"Malformed YAML: {ex.Message}";
            problems.Add(RuleProblem.Error(null, message));
            return new RuleParseResult(rules, problems);
        }

        if (stream.Documents.Count == 0) return new RuleParseResult(rules, problems);

        var root = stream.Documents[0].RootNode;
        if (root is YamlScalarNode { Value: null or "" or "~" }) return new RuleParseResult(rules, problems);
        if (root is not YamlMappingNode rootMap)
        {
            problems.Add(RuleProblem.Error(null, "rules.yml must contain a top level 'rules:' list"));
            return new RuleParseResult(rules, problems);
        }

        YamlNode? rulesNode = null;
        foreach (var (key, value) in rootMap.Children)
        {
            var name = (key as YamlScalarNode)?.Value;
            if (name == "rules") rulesNode = value;
            else problems.Add(RuleProblem.Error(null, $"unknown top level key '{name}' (expected 'rules')"));
        }

        switch (rulesNode)
        {
            case null:
            case YamlScalarNode { Value: null or "" or "~" }:
                break;
            case YamlSequenceNode seq:
                var index = 0;
                foreach (var node in seq.Children)
                {
                    index++;
                    if (ReadRule(node, index, problems) is { } rule) rules.Add(rule);
                }

                break;
            default:
                problems.Add(RuleProblem.Error(null, "'rules' must be a list"));
                break;
        }

        return new RuleParseResult(rules, problems);
    }

    private static Rule? ReadRule(YamlNode node, int index, List<RuleProblem> problems)
    {
        var ctx = new ParseContext(problems);
        if (node is not YamlMappingNode map)
        {
            problems.Add(RuleProblem.Error(null, $"rule #{index} must be a map with name, when and then"));
            return null;
        }

        string? name = null, note = null;
        var enabled = true;
        var stop = true;
        YamlNode? whenNode = null, thenNode = null;
        var failed = false;

        // Name first so later messages can mention it
        if (map.Children.TryGetValue(new YamlScalarNode("name"), out var nameNode) && nameNode is YamlScalarNode { Value: { Length: > 0 } n })
            name = n;
        else
        {
            problems.Add(RuleProblem.Error(null, $"rule #{index} has no name"));
            failed = true;
        }

        ctx.RuleName = name ?? $"#{index}";

        foreach (var (keyNode, valueNode) in map.Children)
        {
            var key = (keyNode as YamlScalarNode)?.Value ?? "";
            switch (key)
            {
                case "name": break;
                case "note": note = (valueNode as YamlScalarNode)?.Value; break;
                case "enabled":
                    if (!ReadBool(valueNode, out enabled)) { ctx.Error("'enabled' must be true or false"); failed = true; }
                    break;
                case "stop":
                    if (!ReadBool(valueNode, out stop)) { ctx.Error("'stop' must be true or false"); failed = true; }
                    break;
                case "when": whenNode = valueNode; break;
                case "then": thenNode = valueNode; break;
                default:
                    ctx.Error($"unknown rule key '{key}' (expected {string.Join(", ", RuleKeys)})");
                    failed = true;
                    break;
            }
        }

        Condition? when = null;
        if (whenNode is null)
        {
            ctx.Error("missing 'when'");
            failed = true;
        }
        else
        {
            when = ReadCondition(whenNode, ctx);
            failed |= when is null;
        }

        var actions = new List<RuleAction>();
        if (thenNode is null)
        {
            ctx.Error("missing 'then'");
            failed = true;
        }
        else if (thenNode is not YamlSequenceNode thenSeq)
        {
            ctx.Error("'then' must be a list of actions");
            failed = true;
        }
        else
        {
            foreach (var actionNode in thenSeq.Children)
            {
                var action = ReadAction(actionNode, ctx);
                if (action is null) failed = true;
                else actions.Add(action);
            }
        }

        if (failed || name is null || when is null) return null;
        return new Rule(name, when, actions, string.IsNullOrEmpty(note) ? null : note, enabled, stop);
    }

    private static bool ReadBool(YamlNode node, out bool value)
    {
        value = false;
        return node is YamlScalarNode { Value: { } text } && bool.TryParse(text, out value);
    }

    private static RuleAction? ReadAction(YamlNode node, ParseContext ctx)
    {
        if (node is not YamlMappingNode { Children.Count: 1 } map)
        {
            ctx.Error("each action must be a single 'name: value' entry, e.g. 'set_account: Expenses:Food'");
            return null;
        }

        var (keyNode, valueNode) = map.Children.First();
        var key = (keyNode as YamlScalarNode)?.Value ?? "";
        var spec = RuleVocabulary.Actions.FirstOrDefault(a => a.Key == key);
        if (spec is null)
        {
            ctx.Error($"unknown action '{key}' (expected {string.Join(", ", RuleVocabulary.Actions.Select(a => a.Key))})");
            return null;
        }

        return spec.Read(valueNode, ctx);
    }

    /// <summary>
    /// A mapping is an implicit <c>all</c> of its entries; each entry is a leaf or a combinator.
    /// </summary>
    private static Condition? ReadCondition(YamlNode node, ParseContext ctx)
    {
        if (node is not YamlMappingNode map)
        {
            ctx.Error("a condition must be a map such as '{ description: ..., amount: { lt: 10 } }'");
            return null;
        }

        var parts = new List<Condition>();
        var failed = false;
        foreach (var (keyNode, valueNode) in map.Children)
        {
            var key = (keyNode as YamlScalarNode)?.Value ?? "";
            Condition? part;
            switch (key)
            {
                case "all":
                case "any":
                    part = ReadList(valueNode, key, ctx);
                    break;
                case "not":
                    part = ReadCondition(valueNode, ctx) is { } inner ? new NotCondition(inner) : null;
                    break;
                default:
                    var leaf = RuleVocabulary.Leaves.FirstOrDefault(l => l.Key == key);
                    if (leaf is null)
                    {
                        var known = RuleVocabulary.Leaves.Select(l => l.Key).Concat(RuleVocabulary.Combinators);
                        ctx.Error($"unknown condition field '{key}' (expected {string.Join(", ", known)})");
                        part = null;
                    }
                    else part = leaf.Read(valueNode, ctx);

                    break;
            }

            if (part is null) failed = true;
            else parts.Add(part);
        }

        if (failed) return null;
        return parts.Count == 1 ? parts[0] : new AllCondition(parts);
    }

    private static Condition? ReadList(YamlNode node, string key, ParseContext ctx)
    {
        if (node is not YamlSequenceNode seq)
        {
            ctx.Error($"'{key}' must be a list of conditions");
            return null;
        }

        var children = new List<Condition>();
        var failed = false;
        foreach (var child in seq.Children)
        {
            if (ReadCondition(child, ctx) is { } c) children.Add(c);
            else failed = true;
        }

        if (failed) return null;
        return key == "all" ? new AllCondition(children) : new AnyCondition(children);
    }

    // ------------------------------------------------------------------------------------------------------
    // Writing
    // ------------------------------------------------------------------------------------------------------

    public static string Serialize(IEnumerable<Rule> rules)
    {
        var list = new YamlSequenceNode();
        foreach (var rule in rules) list.Add(WriteRule(rule));

        var root = new YamlMappingNode { { new YamlScalarNode("rules"), list } };
        var stream = new YamlStream(new YamlDocument(root));
        using var writer = new StringWriter { NewLine = "\n" };
        stream.Save(writer, assignAnchors: false);

        // YamlStream.Save wraps the document in `---` / `...` markers; trim them for a clean file
        var lines = writer.ToString().Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[0] == "---") lines.RemoveAt(0);
        while (lines.Count > 0 && (lines[^1] == "" || lines[^1] == "...")) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines) + "\n";
    }

    private static YamlNode WriteRule(Rule rule)
    {
        var map = new YamlMappingNode { { "name", rule.Name } };
        if (!string.IsNullOrEmpty(rule.Note)) map.Add("note", rule.Note);
        if (!rule.Enabled) map.Add("enabled", "false");
        if (!rule.Stop) map.Add("stop", "false");
        map.Add("when", WriteCondition(rule.When));

        var then = new YamlSequenceNode();
        foreach (var action in rule.Then)
        {
            var spec = RuleVocabulary.Actions.First(a => a.Key == action.Key);
            then.Add(new YamlMappingNode { { new YamlScalarNode(action.Key), spec.Write(action) } });
        }

        map.Add("then", then);
        return map;
    }

    /// <summary>
    /// Flat ANDs of distinct keys collapse to the terse shorthand (a plain map under <c>when</c>).
    /// </summary>
    public static YamlNode WriteCondition(Condition condition)
    {
        var map = new YamlMappingNode();
        switch (condition)
        {
            case Leaf leaf:
                map.Add(leaf.Key, RuleVocabulary.Leaves.First(l => l.Key == leaf.Key).Write(leaf));
                break;
            case NotCondition not:
                map.Add("not", WriteCondition(not.Inner));
                break;
            case AnyCondition any:
                map.Add("any", WriteList(any.Conditions));
                break;
            case AllCondition all:
                var entries = all.Conditions.Select(WriteCondition).Cast<YamlMappingNode>().ToList();
                var keys = entries.SelectMany(e => e.Children.Keys.Select(k => ((YamlScalarNode)k).Value!)).ToList();
                if (entries.Count > 0 && entries.All(e => e.Children.Count == 1) && keys.Distinct().Count() == keys.Count)
                {
                    foreach (var e in entries)
                    {
                        var (k, v) = e.Children.First();
                        map.Add(k, v);
                    }
                }
                else map.Add("all", WriteList(all.Conditions));

                break;
            default:
                throw new ArgumentException($"Unsupported condition {condition.GetType().Name}");
        }

        return map;
    }

    private static YamlSequenceNode WriteList(IEnumerable<Condition> conditions)
    {
        var seq = new YamlSequenceNode();
        foreach (var c in conditions) seq.Add(WriteCondition(c));
        return seq;
    }
}

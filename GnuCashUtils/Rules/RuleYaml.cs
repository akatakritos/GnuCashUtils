using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GnuCashUtils.Rules;

public sealed record RuleParseResult(IReadOnlyList<Rule> Rules, IReadOnlyList<RuleProblem> Problems)
{
    public bool HasErrors => Problems.Any(p => p.Severity == ProblemSeverity.Error);
}

/// <summary>
/// Reads and writes rules.yml. The file is written by the rules editor, so it is a plain typed document (see the
/// DTOs below) with a <c>type:</c> on every condition and action, and no shorthand. Parsing never throws: a file
/// that can't be read gives a single error problem.
/// </summary>
public static class RuleYaml
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .Build();

    public static RuleParseResult Parse(string yaml)
    {
        try
        {
            var file = Deserializer.Deserialize<RulesFileDto?>(new StringReader(yaml));
            var rules = (file?.Rules ?? []).Select((dto, i) => ToRule(dto, i + 1)).ToList();
            return new RuleParseResult(rules, []);
        }
        catch (RuleFormatException ex)
        {
            return new RuleParseResult([], [RuleProblem.Error(null, ex.Message)]);
        }
        catch (YamlException ex)
        {
            return new RuleParseResult([], [RuleProblem.Error(null, $"Malformed YAML: {ex.InnerException?.Message ?? ex.Message}")]);
        }
    }

    /// <summary>The action types a rule's <c>then</c> list accepts, in display order.</summary>
    public static IReadOnlyList<string> ActionKeys { get; } = ["set_account", "set_description", "set_memo", "add_tag", "ignore"];

    /// <summary>Parses the YAML of a single <c>when</c> block. Blank text means no conditions yet. Never throws.</summary>
    public static (Condition? Condition, IReadOnlyList<string> Errors) ParseCondition(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return (new AllCondition([]), []);
        try
        {
            var dto = Deserializer.Deserialize<ConditionDto?>(new StringReader(yaml));
            return dto is null ? (new AllCondition([]), []) : (ToCondition(dto), []);
        }
        catch (RuleFormatException ex)
        {
            return (null, [ex.Message]);
        }
        catch (YamlException ex)
        {
            return (null, [$"Malformed YAML: {ex.InnerException?.Message ?? ex.Message}"]);
        }
    }

    /// <summary>The YAML for a single condition.</summary>
    public static string SerializeCondition(Condition condition) => Serializer.Serialize(ToDto(condition));

    public static string Serialize(IEnumerable<Rule> rules) =>
        Serializer.Serialize(new RulesFileDto { Rules = rules.Select(ToDto).ToList() });

    // ---- file -> model ----

    private static Rule ToRule(RuleDto dto, int index)
    {
        var name = dto.Name;
        if (string.IsNullOrWhiteSpace(name)) throw new RuleFormatException($"rule #{index} has no name");

        try
        {
            var when = ToCondition(dto.When ?? throw new RuleFormatException("missing 'when'"));
            var then = (dto.Then ?? throw new RuleFormatException("missing 'then'")).Select(ToAction).ToList();
            return new Rule(name, when, then, string.IsNullOrEmpty(dto.Note) ? null : dto.Note, dto.Enabled ?? true, dto.Stop ?? true);
        }
        catch (RuleFormatException ex)
        {
            throw new RuleFormatException($"rule '{name}': {ex.Message}");
        }
    }

    private static Condition ToCondition(ConditionDto dto) => dto.Type switch
    {
        "description" => new DescriptionCondition(Required(dto.Pattern, "description needs a 'pattern'")),
        "amount_lt" => new AmountLessThan(Value(dto)),
        "amount_lte" => new AmountAtMost(Value(dto)),
        "amount_gt" => new AmountGreaterThan(Value(dto)),
        "amount_gte" => new AmountAtLeast(Value(dto)),
        "amount_eq" => new AmountEquals(Value(dto)),
        "amount_between" => new AmountBetween(
            dto.Min ?? throw new RuleFormatException("amount_between needs a 'min'"),
            dto.Max ?? throw new RuleFormatException("amount_between needs a 'max'")),
        "bank" => new BankCondition(dto.Banks ?? throw new RuleFormatException("bank needs 'banks'")),
        "all" => new AllCondition(Children(dto)),
        "any" => new AnyCondition(Children(dto)),
        "not" => new NotCondition(ToCondition(dto.Condition ?? throw new RuleFormatException("not needs a 'condition'"))),
        _ => throw new RuleFormatException($"unknown condition type '{dto.Type}'"),
    };

    private static List<Condition> Children(ConditionDto dto) =>
        (dto.Conditions ?? throw new RuleFormatException($"{dto.Type} needs 'conditions'")).Select(ToCondition).ToList();

    private static decimal Value(ConditionDto dto) =>
        dto.Value ?? throw new RuleFormatException($"{dto.Type} needs a 'value'");

    private static RuleAction ToAction(ActionDto dto) => dto.Type switch
    {
        "set_account" => new SetAccountAction(Required(dto.Account, "set_account needs an 'account'")),
        "set_description" => new SetDescriptionAction(Required(dto.Description, "set_description needs a 'description'")),
        "set_memo" => new SetMemoAction(Required(dto.Memo, "set_memo needs a 'memo'")),
        "add_tag" => new AddTagAction(Required(dto.Tag, "add_tag needs a 'tag'")),
        "ignore" => new IgnoreAction(dto.Ignore ?? true),
        _ => throw new RuleFormatException($"unknown action type '{dto.Type}'"),
    };

    private static string Required(string? value, string message) =>
        string.IsNullOrEmpty(value) ? throw new RuleFormatException(message) : value;

    // ---- model -> file ----

    private static RuleDto ToDto(Rule rule) => new()
    {
        Name = rule.Name,
        Note = string.IsNullOrEmpty(rule.Note) ? null : rule.Note,
        Enabled = rule.Enabled ? null : false,
        Stop = rule.Stop ? null : false,
        When = ToDto(rule.When),
        Then = rule.Then.Select(ToDto).ToList(),
    };

    private static ConditionDto ToDto(Condition condition) => condition switch
    {
        DescriptionCondition d => new ConditionDto { Type = d.Key, Pattern = d.Pattern },
        AmountBetween a => new ConditionDto { Type = a.Key, Min = a.Min, Max = a.Max },
        AmountLessThan a => new ConditionDto { Type = a.Key, Value = a.Value },
        AmountAtMost a => new ConditionDto { Type = a.Key, Value = a.Value },
        AmountGreaterThan a => new ConditionDto { Type = a.Key, Value = a.Value },
        AmountAtLeast a => new ConditionDto { Type = a.Key, Value = a.Value },
        AmountEquals a => new ConditionDto { Type = a.Key, Value = a.Value },
        BankCondition b => new ConditionDto { Type = b.Key, Banks = b.Banks.ToList() },
        AllCondition all => new ConditionDto { Type = "all", Conditions = all.Conditions.Select(ToDto).ToList() },
        AnyCondition any => new ConditionDto { Type = "any", Conditions = any.Conditions.Select(ToDto).ToList() },
        NotCondition not => new ConditionDto { Type = "not", Condition = ToDto(not.Inner) },
        _ => throw new ArgumentException($"Unsupported condition {condition.GetType().Name}"),
    };

    private static ActionDto ToDto(RuleAction action) => action switch
    {
        SetAccountAction a => new ActionDto { Type = a.Key, Account = a.Account },
        SetDescriptionAction a => new ActionDto { Type = a.Key, Description = a.Description },
        SetMemoAction a => new ActionDto { Type = a.Key, Memo = a.Memo },
        AddTagAction a => new ActionDto { Type = a.Key, Tag = a.Tag },
        IgnoreAction a => new ActionDto { Type = a.Key, Ignore = a.Ignore ? null : false },
        _ => throw new ArgumentException($"Unsupported action {action.GetType().Name}"),
    };
}

/// <summary>The file is not a valid rules file. The message says what is wrong.</summary>
public sealed class RuleFormatException(string message) : Exception(message);

// The shape of rules.yml. Unknown keys fail the load (YamlDotNet is strict by default).

public sealed class RulesFileDto
{
    public List<RuleDto>? Rules { get; set; }
}

public sealed class RuleDto
{
    public string? Name { get; set; }
    public string? Note { get; set; }
    public bool? Enabled { get; set; }
    public bool? Stop { get; set; }
    public ConditionDto? When { get; set; }
    public List<ActionDto>? Then { get; set; }
}

/// <summary>One condition. <c>type</c> picks the kind; the other keys are the ones that kind uses.</summary>
public sealed class ConditionDto
{
    public string? Type { get; set; }
    public string? Pattern { get; set; }
    public decimal? Value { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public List<string>? Banks { get; set; }
    public List<ConditionDto>? Conditions { get; set; }
    public ConditionDto? Condition { get; set; }
}

/// <summary>One action. <c>type</c> picks the kind; the other key is the value it sets.</summary>
public sealed class ActionDto
{
    public string? Type { get; set; }
    public string? Account { get; set; }
    public string? Description { get; set; }
    public string? Memo { get; set; }
    public string? Tag { get; set; }
    public bool? Ignore { get; set; }
}

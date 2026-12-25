using AwesomeAssertions;
using GnuCashUtils.Rules;

namespace GnuCashUtils.Tests.Rules;

public static class RuleTestHelpers
{
    /// <summary>Parses rules yaml, failing the test on any parse problem.</summary>
    public static List<Rule> ParseRules(string yaml)
    {
        var parsed = RuleYaml.Parse(yaml);
        parsed.Problems.Should().BeEmpty();
        return parsed.Rules.ToList();
    }

    public static CompiledRules Compile(string yaml) => CompiledRules.Compile(ParseRules(yaml));

    /// <summary>A complete, order-sensitive text rendering of a rule for structural comparison.</summary>
    public static string Dump(Rule r) =>
        $"{r.Name}|note={r.Note}|enabled={r.Enabled}|stop={r.Stop}|when={Dump(r.When)}|then=[{string.Join(";", r.Then.Select(a => a.GetType().Name + ":" + a))}]";

    public static string Dump(IEnumerable<Rule> rules) => string.Join("\n", rules.Select(Dump));

    public static string Dump(Condition c) => c switch
    {
        DescriptionCondition d => $"desc({d.Pattern})",
        AmountBetween a => $"{a.Key}({a.Min},{a.Max})",
        AmountLessThan a => $"{a.Key}({a.Value})",
        AmountAtMost a => $"{a.Key}({a.Value})",
        AmountGreaterThan a => $"{a.Key}({a.Value})",
        AmountAtLeast a => $"{a.Key}({a.Value})",
        AmountEquals a => $"{a.Key}({a.Value})",
        BankCondition b => $"bank({string.Join(",", b.Banks)})",
        AllCondition x => $"all[{string.Join(",", x.Conditions.Select(Dump))}]",
        AnyCondition x => $"any[{string.Join(",", x.Conditions.Select(Dump))}]",
        NotCondition n => $"not({Dump(n.Inner)})",
        _ => throw new ArgumentException(c.GetType().Name),
    };

    /// <summary>The two rules that used to live in config.yml, in the new format.</summary>
    public const string PortedRules = """
        rules:
        - name: gas snack
          when:
            type: all
            conditions:
            - type: description
              pattern: QT|casey
            - type: amount_lt
              value: 10
          then:
          - type: set_account
            account: Expenses:Dining:Quick Service
        - name: QuikTrip gas
          when:
            type: description
            pattern: QT|casey
          then:
          - type: set_account
            account: Expenses:Auto:Gas
        """;
}

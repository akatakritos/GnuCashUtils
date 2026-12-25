using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RuleExplainTests
{
    private const string Yaml = """
        rules:
        - name: off
          enabled: false
          when:
            type: description
            pattern: QT
          then:
          - type: set_account
            account: Expenses:Off
        - name: clean
          stop: false
          when:
            type: description
            pattern: ^QT
          then:
          - type: set_description
            description: QuikTrip
        - name: snack
          when:
            type: all
            conditions:
            - type: description
              pattern: QuikTrip
            - type: amount_lt
              value: 10
          then:
          - type: set_account
            account: Expenses:Dining
        - name: gas
          when:
            type: description
            pattern: QuikTrip
          then:
          - type: set_account
            account: Expenses:Gas
        - name: never
          when:
            type: description
            pattern: QuikTrip
          then:
          - type: set_account
            account: Expenses:Never
        """;

    [Fact]
    public void ItReportsFiredSkippedDisabledAndNotReached()
    {
        var explanation = Compile(Yaml).Explain("QT 55", 40m, null);

        explanation.Outcomes.Select(o => (o.RuleName, o.Kind)).Should().Equal(
            ("off", RuleOutcomeKind.Disabled),
            ("clean", RuleOutcomeKind.Fired),
            ("snack", RuleOutcomeKind.NoMatch),
            ("gas", RuleOutcomeKind.Fired),
            ("never", RuleOutcomeKind.NotReached));
        explanation.Result.Account.Should().Be("Expenses:Gas");
    }

    [Fact]
    public void NoMatchSaysWhichConditionFailed()
    {
        var explanation = Compile(Yaml).Explain("QT 55", 40m, null);

        explanation.Outcomes.Single(o => o.RuleName == "snack").Detail.Should().Be("did not match: amount < 10");
    }

    [Fact]
    public void FiredOutcomesSayWhetherEvaluationContinues()
    {
        var outcomes = Compile(Yaml).Explain("QT 55", 40m, null).Outcomes;

        outcomes.Single(o => o.RuleName == "clean").Detail.Should().StartWith("matched, evaluation continues");
        outcomes.Single(o => o.RuleName == "gas").Detail.Should().StartWith("matched, stops evaluation");
        outcomes.Single(o => o.RuleName == "never").Detail.Should().Contain("stopped by 'gas'");
    }

    [Fact]
    public void ExplainAndEvaluateAgree()
    {
        var rules = Compile(Yaml);

        var evaluated = rules.Evaluate("QT 55", 5m, null);
        var explained = rules.Explain("QT 55", 5m, null).Result;

        explained.Account.Should().Be(evaluated.Account).And.Be("Expenses:Dining");
        explained.Description.Should().Be(evaluated.Description);
        explained.Trace.Select(t => t.RuleName).Should().Equal(evaluated.Trace.Select(t => t.RuleName));
    }
}

public class RuleSummaryTests
{
    [Theory]
    [InlineData("{ type: description, pattern: QT }", "description ~ /QT/")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT }, { type: amount_lt, value: 10 } ] }", "description ~ /QT/ AND amount < 10")]
    [InlineData("{ type: all, conditions: [ { type: amount_gt, value: 5 }, { type: amount_lt, value: 15 } ] }", "amount > 5 AND amount < 15")]
    [InlineData("{ type: amount_between, min: 5, max: 15 }", "amount between 5 and 15")]
    [InlineData("{ type: bank, banks: [Discover] }", "bank = Discover")]
    [InlineData("{ type: bank, banks: [Discover, Chase] }", "bank in Discover, Chase")]
    [InlineData("{ type: not, condition: { type: description, pattern: GRILL } }", "NOT description ~ /GRILL/")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT }, { type: any, conditions: [ { type: amount_gt, value: 100 }, { type: description, pattern: PRIME } ] } ] }",
        "description ~ /QT/ AND (amount > 100 OR description ~ /PRIME/)")]
    [InlineData("{ type: all, conditions: [ { type: any, conditions: [ { type: all, conditions: [ { type: amount_gt, value: 100 }, { type: amount_lt, value: 200 } ] }, { type: description, pattern: X } ] }, { type: not, condition: { type: bank, banks: [B] } } ] }",
        "((amount > 100 AND amount < 200) OR description ~ /X/) AND NOT bank = B")]
    public void ItDescribesConditions(string when, string expected)
    {
        var rule = ParseRules($"rules:\n  - name: r\n    when: {when}\n    then: [ {{ type: set_account, account: A }} ]\n")[0];

        RuleSummary.Describe(rule.When).Should().Be(expected);
    }

    [Fact]
    public void ItDescribesActions()
    {
        RuleSummary.DescribeActions([new SetAccountAction("A:B"), new AddTagAction("car"), new IgnoreAction(true)])
            .Should().Be("account → A:B; tag + car; ignore");
        RuleSummary.DescribeActions([]).Should().Be("(no actions)");
    }

    [Fact]
    public void EmptyConditionsReadAsNoConditions()
        => RuleSummary.Describe(new AllCondition([])).Should().Be("(no conditions)");

    [Fact]
    public void ConditionYamlRoundTripsAndBlankMeansNoConditions()
    {
        var (condition, errors) = RuleYaml.ParseCondition("type: all\nconditions:\n- type: description\n  pattern: QT\n- type: amount_lt\n  value: 10\n");
        errors.Should().BeEmpty();
        Dump(condition!).Should().Be("all[desc(QT),amount_lt(10)]");
        RuleYaml.SerializeCondition(condition!).Should().Be("type: all\nconditions:\n- type: description\n  pattern: QT\n- type: amount_lt\n  value: 10\n");

        RuleYaml.ParseCondition("").Condition.Should().BeOfType<AllCondition>().Which.Conditions.Should().BeEmpty();
        RuleYaml.ParseCondition("  \n").Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData("description: [unclosed", "Malformed YAML")]
    [InlineData("type: merchant", "unknown condition type 'merchant'")]
    [InlineData("type: amount\nlt: lots", "Malformed YAML")]
    [InlineData("- just\n- a list", "Malformed YAML")]
    public void BadConditionYamlGivesMessagesNotExceptions(string yaml, string expected)
    {
        var (condition, errors) = RuleYaml.ParseCondition(yaml);

        condition.Should().BeNull();
        errors.Should().Contain(e => e.Contains(expected));
    }
}

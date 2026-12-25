using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RuleYamlTests
{
    private const string FullExample = """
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
            type: all
            conditions:
            - type: description
              pattern: QT|casey
            - type: not
              condition:
                type: description
                pattern: QT GRILL
          then:
          - type: set_account
            account: Expenses:Auto:Gas
          - type: set_description
            description: QuikTrip
          - type: add_tag
            tag: car
        - name: clean Amazon
          stop: false
          when:
            type: description
            pattern: ^AMAZON
          then:
          - type: set_description
            description: Amazon
        - name: Amazon on Discover
          when:
            type: all
            conditions:
            - type: bank
              banks:
              - Discover
            - type: description
              pattern: ^Amazon$
            - type: any
              conditions:
              - type: amount_gt
                value: 100
              - type: description
                pattern: PRIME
          then:
          - type: set_account
            account: Expenses:Shopping
          - type: set_memo
            memo: needs receipt review
        - name: card payment
          note: already entered from the bank-side import
          enabled: false
          when:
            type: description
            pattern: PAYMENT THANK YOU
          then:
          - type: ignore
        """;

    [Fact]
    public void ItParsesTheDocumentedExample()
    {
        var rules = ParseRules(FullExample);

        rules.Select(r => r.Name).Should().Equal("gas snack", "QuikTrip gas", "clean Amazon", "Amazon on Discover", "card payment");
        Dump(rules[0].When).Should().Be("all[desc(QT|casey),amount_lt(10)]");
        rules[0].Stop.Should().BeTrue();
        rules[0].Enabled.Should().BeTrue();

        rules[1].Then.Should().Equal(new SetAccountAction("Expenses:Auto:Gas"), new SetDescriptionAction("QuikTrip"), new AddTagAction("car"));
        rules[2].Stop.Should().BeFalse();
        rules[3].Then.Should().Equal(new SetAccountAction("Expenses:Shopping"), new SetMemoAction("needs receipt review"));
        rules[4].Note.Should().Be("already entered from the bank-side import");
        rules[4].Enabled.Should().BeFalse();
        rules[4].Then.Should().Equal(new IgnoreAction(true));
    }

    [Fact]
    public void ASingleKeyWhenIsTheLeafItself()
    {
        ParseRules("""
            rules:
            - name: r
              when:
                type: description
                pattern: QT
              then:
              - type: set_account
                account: A
            """)[0].When.Should().Be(new DescriptionCondition("QT"));
    }

    [Fact]
    public void BankAcceptsAListAndAnAmountBetween()
    {
        var rule = ParseRules("""
            rules:
            - name: r
              when:
                type: all
                conditions:
                - type: bank
                  banks:
                  - Discover
                  - Chase
                - type: amount_between
                  min: 5
                  max: 15.5
              then:
              - type: set_account
                account: A
            """)[0];

        var all = rule.When.Should().BeOfType<AllCondition>().Subject;
        all.Conditions[0].Should().BeOfType<BankCondition>().Which.Banks.Should().Equal("Discover", "Chase");
        all.Conditions[1].Should().Be(new AmountBetween(5m, 15.5m));
    }

    [Fact]
    public void EmptyFilesAndMissingRulesKeyMeanNoRules()
    {
        RuleYaml.Parse("").Rules.Should().BeEmpty();
        RuleYaml.Parse("").Problems.Should().BeEmpty();
        RuleYaml.Parse("# nothing here\n").Problems.Should().BeEmpty();
        RuleYaml.Parse("rules:\n").Rules.Should().BeEmpty();
        RuleYaml.Parse("rules: []\n").Problems.Should().BeEmpty();
    }

    [Fact]
    public void MalformedYamlIsReportedNotThrown()
    {
        var result = RuleYaml.Parse("rules:\n  - name: [unclosed\n");

        result.HasErrors.Should().BeTrue();
        result.Problems[0].Message.Should().StartWith("Malformed YAML");
    }

    private const string Then = "    then: [ { type: set_account, account: A } ]\n";

    [Theory]
    [InlineData("rules:\n  - name: r\n    when: { type: description, pattern: x }\n" + Then + "    colour: red\n", "colour")]
    [InlineData("rules:\n  - name: r\n    when: { type: merchant }\n" + Then, "unknown condition type 'merchant'")]
    [InlineData("rules:\n  - name: r\n    when: { type: description, pattern: x }\n    then: [ { type: frobnicate } ]\n", "unknown action type 'frobnicate'")]
    [InlineData("rules:\n  - name: r\n    when: { type: amount_between, min: 1 }\n" + Then, "needs a 'max'")]
    [InlineData("rules:\n  - name: r\n    when: { type: amount_lt }\n" + Then, "needs a 'value'")]
    [InlineData("rules:\n  - name: r\n    when: { type: description }\n" + Then, "needs a 'pattern'")]
    [InlineData("rules:\n  - when: { type: description, pattern: x }\n" + Then, "has no name")]
    [InlineData("rules:\n  - name: r\n" + Then, "missing 'when'")]
    [InlineData("rules:\n  - name: r\n    when: { type: description, pattern: x }\n", "missing 'then'")]
    [InlineData("rulez:\n  - name: r\n", "rulez")]
    public void BadFilesGiveASingleError(string yaml, string expectedMessage)
    {
        var result = RuleYaml.Parse(yaml);

        result.HasErrors.Should().BeTrue();
        result.Problems.Should().ContainSingle().Which.Message.Should().Contain(expectedMessage);
    }

    [Fact]
    public void ProblemsNameTheRule()
    {
        var result = RuleYaml.Parse("rules:\n  - name: my rule\n    when: { type: merchant }\n" + Then);

        result.Problems.Should().ContainSingle().Which.Message.Should().StartWith("rule 'my rule':");
    }

    // ---- serializer ----

    [Fact]
    public void SerializeThenParseGivesTheSameRules()
    {
        var original = ParseRules(FullExample);

        var roundTripped = ParseRules(RuleYaml.Serialize(original));

        Dump(roundTripped).Should().Be(Dump(original));
    }

    [Fact]
    public void SerializationIsStable()
    {
        var first = RuleYaml.Serialize(ParseRules(FullExample));
        var second = RuleYaml.Serialize(ParseRules(first));

        second.Should().Be(first);
    }

    [Fact]
    public void OnlyNonDefaultFlagsAreWritten()
    {
        var text = RuleYaml.Serialize([new Rule("r", new DescriptionCondition("x"), [new SetAccountAction("A")])]);

        text.Should().NotContain("enabled").And.NotContain("stop").And.NotContain("note");
        text.Should().NotContain("---").And.NotContain("...");
    }

    [Fact]
    public void TrickyStringsSurviveARoundTrip()
    {
        string[] tricky = ["a: b", "- dash", "#hash", "'quoted'", "\"dq\"", "true", "12", "null", "multi\nline", " padded ", "{curly}", "[sq]", "*star", "&amp", "back\\slash", "tab\tx", "ünï", "%pct", "@at", "!bang", "|pipe", ">gt", "a #b"];
        var rules = tricky.Select((t, i) => new Rule($"rule {i}: {t}", new DescriptionCondition(t),
            [new SetAccountAction("Expenses:" + t), new SetDescriptionAction(t), new SetMemoAction(t), new AddTagAction(t)], Note: t)).ToList();

        var yaml = RuleYaml.Serialize(rules);
        var parsed = RuleYaml.Parse(yaml);

        parsed.Problems.Should().BeEmpty();
        Dump(parsed.Rules).Should().Be(Dump(rules));
        RuleYaml.Serialize(parsed.Rules).Should().Be(yaml);
    }

    [Fact]
    public void EveryFieldAndActionRoundTrips()
    {
        var rule = new Rule("everything",
            new AllCondition([
                new DescriptionCondition("QT|casey"),
                new AmountLessThan(1), new AmountAtMost(2), new AmountGreaterThan(3), new AmountAtLeast(4), new AmountEquals(5.25m), new AmountBetween(6, 7),
                new BankCondition(["Discover", "Chase"]),
                new NotCondition(new AnyCondition([new BankCondition(["X"]), new DescriptionCondition("y")])),
            ]),
            [new SetAccountAction("A:B"), new SetDescriptionAction("d"), new SetMemoAction("m"), new AddTagAction("t=v"), new IgnoreAction(true)],
            Note: "n", Enabled: false, Stop: false);

        var parsed = ParseRules(RuleYaml.Serialize([rule]));

        Dump(parsed).Should().Be(Dump(rule));
        Dump(parsed[0].When).Should().Contain("amount_lt(1),amount_lte(2),amount_gt(3),amount_gte(4),amount_eq(5.25),amount_between(6,7)");
    }

    [Fact]
    public void AnEmptyRuleListSerializesToAParsableFile()
    {
        var text = RuleYaml.Serialize([]);

        RuleYaml.Parse(text).Should().BeEquivalentTo(new RuleParseResult([], []));
    }
}

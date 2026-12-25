using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RuleYamlTests
{
    private const string FullExample = """
        rules:
          # Shorthand: a plain map under `when` means "all of these"
          - name: gas snack
            when: { description: "QT|casey", amount: { lt: 10 } }
            then:
              - set_account: Expenses:Dining:Quick Service

          - name: QuikTrip gas
            when:
              all:
                - description: "QT|casey"
                - not: { description: "QT GRILL" }
            then:
              - set_account: Expenses:Auto:Gas
              - set_description: QuikTrip
              - add_tag: car

          - name: clean Amazon
            when: { description: "^AMAZON" }
            stop: false
            then:
              - set_description: Amazon

          - name: Amazon on Discover
            when:
              all:
                - bank: Discover
                - description: "^Amazon$"
                - any:
                    - amount: { gt: 100 }
                    - description: "PRIME"
            then:
              - set_account: Expenses:Shopping
              - set_memo: needs receipt review

          - name: card payment
            note: already entered from the bank-side import
            enabled: false
            when: { description: "PAYMENT THANK YOU" }
            then:
              - ignore: true
        """;

    [Fact]
    public void ItParsesTheDocumentedExample()
    {
        var rules = ParseRules(FullExample);

        rules.Select(r => r.Name).Should().Equal("gas snack", "QuikTrip gas", "clean Amazon", "Amazon on Discover", "card payment");
        Dump(rules[0].When).Should().Be("all[desc(QT|casey),amount(10,,,,,)]");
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
                when: { description: QT }
                then: [ { set_account: A } ]
            """)[0].When.Should().Be(new DescriptionCondition("QT"));
    }

    [Fact]
    public void BankAcceptsAListAndAnAmountBetween()
    {
        var rule = ParseRules("""
            rules:
              - name: r
                when: { bank: [Discover, Chase], amount: { between: [5, 15.5] } }
                then: [ { set_account: A } ]
            """)[0];

        var all = rule.When.Should().BeOfType<AllCondition>().Subject;
        all.Conditions[0].Should().BeOfType<BankCondition>().Which.Banks.Should().Equal("Discover", "Chase");
        all.Conditions[1].Should().Be(new AmountCondition(Between: (5m, 15.5m)));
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

    [Theory]
    [InlineData("rules:\n  - name: r\n    when: { description: x }\n    then: [ { set_account: A } ]\n    colour: red\n", "unknown rule key 'colour'")]
    [InlineData("rules:\n  - name: r\n    when: { merchant: x }\n    then: [ { set_account: A } ]\n", "unknown condition field 'merchant'")]
    [InlineData("rules:\n  - name: r\n    when: { amount: { around: 5 } }\n    then: [ { set_account: A } ]\n", "unknown amount operator 'around'")]
    [InlineData("rules:\n  - name: r\n    when: { description: x }\n    then: [ { frobnicate: A } ]\n", "unknown action 'frobnicate'")]
    [InlineData("rules:\n  - name: r\n    when: { amount: { lt: lots } }\n    then: [ { set_account: A } ]\n", "must be a number")]
    [InlineData("rules:\n  - name: r\n    when: { amount: { between: [1] } }\n    then: [ { set_account: A } ]\n", "list of two numbers")]
    [InlineData("rules:\n  - name: r\n    stop: maybe\n    when: { description: x }\n    then: [ { set_account: A } ]\n", "'stop' must be true or false")]
    [InlineData("rules:\n  - when: { description: x }\n    then: [ { set_account: A } ]\n", "has no name")]
    [InlineData("rules:\n  - name: r\n    then: [ { set_account: A } ]\n", "missing 'when'")]
    [InlineData("rules:\n  - name: r\n    when: { description: x }\n", "missing 'then'")]
    [InlineData("rules:\n  - name: r\n    when: { description: x }\n    then: [ { ignore: sure } ]\n", "'ignore' must be true or false")]
    [InlineData("rulez:\n  - name: r\n", "unknown top level key 'rulez'")]
    public void UnknownKeysOperatorsAndActionsAreErrors(string yaml, string expectedMessage)
    {
        var result = RuleYaml.Parse(yaml);

        result.HasErrors.Should().BeTrue();
        result.Problems.Should().Contain(p => p.Message.Contains(expectedMessage));
    }

    [Fact]
    public void ParseProblemsNameTheRule()
    {
        var result = RuleYaml.Parse("rules:\n  - name: my rule\n    when: { merchant: x }\n    then: [ { set_account: A } ]\n");

        result.Problems.Should().ContainSingle().Which.ToString().Should().StartWith("rule 'my rule':");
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
    public void FlatAndsCollapseToTheShorthandAndNestingKeepsAllLists()
    {
        var text = RuleYaml.Serialize(ParseRules(FullExample));

        text.Should().Contain("when:\n    description: QT|casey\n    amount:\n      lt: 10");
        // two sibling `any`s or a repeated key cannot be a plain map
        RuleYaml.Serialize([new Rule("dup", new AllCondition([new DescriptionCondition("a"), new DescriptionCondition("b")]),
            [new SetAccountAction("A")])]).Should().Contain("all:");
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
                new AmountCondition(Lt: 1, Lte: 2, Gt: 3, Gte: 4, Eq: 5.25m, Between: (6, 7)),
                new BankCondition(["Discover", "Chase"]),
                new NotCondition(new AnyCondition([new BankCondition(["X"]), new DescriptionCondition("y")])),
            ]),
            [new SetAccountAction("A:B"), new SetDescriptionAction("d"), new SetMemoAction("m"), new AddTagAction("t=v"), new IgnoreAction(true)],
            Note: "n", Enabled: false, Stop: false);

        var parsed = ParseRules(RuleYaml.Serialize([rule]));

        Dump(parsed).Should().Be(Dump(rule));
        Dump(parsed[0].When).Should().Contain("amount(1,2,3,4,5.25,(6, 7))");
    }

    [Fact]
    public void AnEmptyRuleListSerializesToAParsableFile()
    {
        var text = RuleYaml.Serialize([]);

        RuleYaml.Parse(text).Should().BeEquivalentTo(new RuleParseResult([], []));
    }
}

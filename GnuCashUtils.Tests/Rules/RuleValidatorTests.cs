using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RuleValidatorTests
{
    private static readonly string[] Banks = ["Discover", "Chase"];

    private static List<RuleProblem> Validate(params Rule[] rules) => RuleValidator.Validate(rules, Banks);

    private static Rule R(string name, Condition when, params RuleAction[] then) => new(name, when, then);

    private static readonly RuleAction Acct = new SetAccountAction("Expenses:X");

    [Fact]
    public void TheShippedExampleFileIsValid()
    {
        var parsed = RuleYaml.Parse(File.ReadAllText(Fixtures.File("rules.yml.example")));

        parsed.Problems.Should().BeEmpty();
        parsed.Rules.Should().HaveCount(5);
        RuleValidator.Validate(parsed.Rules, ["Discover"]).Should().BeEmpty();
    }

    [Fact]
    public void ValidRulesHaveNoProblems()
        => Validate(ParseRules(PortedRules).ToArray()).Should().BeEmpty();

    [Fact]
    public void ABadRegexIsAnError()
    {
        var problems = Validate(R("bad", new DescriptionCondition("QT("), Acct));

        problems.Should().ContainSingle().Which.Should().Match<RuleProblem>(p =>
            p.Severity == ProblemSeverity.Error && p.Rule == "bad" && p.Message.Contains("not a valid regex"));
    }

    [Fact]
    public void AnUnknownBankIsAnError()
    {
        Validate(R("r", new BankCondition(["Discover", "Nope"]), Acct)).Should().ContainSingle()
            .Which.Message.Should().Contain("unknown bank 'Nope'");
    }

    [Fact]
    public void BankNamesMatchIgnoringCase()
        => Validate(R("r", new BankCondition(["discover"]), Acct)).Should().BeEmpty();

    [Fact]
    public void ABadRegexInsideNestedConditionsIsFound()
    {
        var when = new AllCondition([new DescriptionCondition("ok"), new NotCondition(new AnyCondition([new DescriptionCondition("[")]))]);

        Validate(R("r", when, Acct)).Should().ContainSingle().Which.Message.Should().Contain("not a valid regex");
    }

    [Fact]
    public void EmptyWhenAndThenAreErrors()
    {
        var problems = Validate(R("empty when", new AllCondition([]), Acct), R("empty then", new DescriptionCondition("x")));

        problems.Should().Contain(p => p.Rule == "empty when" && p.Message.Contains("'when' must not be empty"));
        problems.Should().Contain(p => p.Rule == "empty then" && p.Message.Contains("at least one action"));
    }

    [Fact]
    public void EmptyAnyIsAnError()
        => Validate(R("r", new AnyCondition([]), Acct)).Should().ContainSingle().Which.Message.Should().Contain("'any'");

    [Fact]
    public void AStoppingRuleNeedsAnAccountOrIgnore()
    {
        Validate(R("only memo", new DescriptionCondition("x"), new SetMemoAction("m"))).Should().ContainSingle()
            .Which.Message.Should().Contain("set_account");
        Validate(R("ignore", new DescriptionCondition("x"), new IgnoreAction(true))).Should().BeEmpty();
        Validate(R("ignore false", new DescriptionCondition("x"), new IgnoreAction(false))).Should().ContainSingle();
    }

    [Fact]
    public void ANormalizingRuleThatDoesNotStopNeedsNoAccount()
    {
        var rule = new Rule("clean", new DescriptionCondition("^AMAZON"), [new SetDescriptionAction("Amazon")], Stop: false);

        Validate(rule).Should().BeEmpty();
    }

    [Fact]
    public void DuplicateNamesAreErrors()
    {
        Validate(R("same", new DescriptionCondition("a"), Acct), R("Same", new DescriptionCondition("b"), Acct))
            .Should().ContainSingle().Which.Message.Should().Contain("unique");
    }

    [Fact]
    public void AnAmountWithNoOperatorsOrReversedBetweenIsAnError()
    {
        Validate(R("r", new AmountCondition(), Acct)).Should().ContainSingle();
        Validate(R("r", new AmountCondition(Between: (10, 5)), Acct)).Should().ContainSingle().Which.Message.Should().Contain("reversed");
    }

    // ---- shadowing ----

    private static List<RuleProblem> Warnings(string yaml)
        => RuleValidator.Validate(ParseRules(yaml), Banks).Where(p => p.Severity == ProblemSeverity.Warning).ToList();

    [Fact]
    public void ALaterRuleThatIsStrictlyNarrowerThanAnEarlierStoppingRuleIsShadowed()
    {
        var warnings = Warnings("""
            rules:
              - name: all QT
                when: { description: QT }
                then: [ { set_account: Expenses:Auto:Gas } ]
              - name: QT snack
                when: { description: QT, amount: { lt: 10 } }
                then: [ { set_account: Expenses:Dining } ]
            """);

        warnings.Should().ContainSingle().Which.Should().Match<RuleProblem>(p =>
            p.Rule == "QT snack" && p.Message.Contains("'all QT'"));
    }

    [Fact]
    public void TheDocumentedOrderingOfGasSnackBeforeGasIsNotShadowed()
        => Warnings(PortedRules).Should().BeEmpty();

    [Fact]
    public void ReversingThePortedRulesShadowsTheSnackRule()
    {
        Warnings("""
            rules:
              - name: QuikTrip gas
                when: { description: "QT|casey" }
                then: [ { set_account: Expenses:Auto:Gas } ]
              - name: gas snack
                when: { description: "QT|casey", amount: { lt: 10 } }
                then: [ { set_account: Expenses:Dining:Quick Service } ]
            """).Should().ContainSingle().Which.Rule.Should().Be("gas snack");
    }

    [Theory]
    [InlineData("{ amount: { lt: 100 } }", "{ amount: { lt: 50 } }", true)]
    [InlineData("{ amount: { lt: 50 } }", "{ amount: { lt: 100 } }", false)]
    [InlineData("{ amount: { lt: 10 } }", "{ amount: { lte: 10 } }", false)]
    [InlineData("{ amount: { lte: 10 } }", "{ amount: { lt: 10 } }", true)]
    [InlineData("{ amount: { gt: 0 } }", "{ amount: { between: [1, 5] } }", true)]
    [InlineData("{ amount: { between: [0, 10] } }", "{ amount: { eq: 5 } }", true)]
    [InlineData("{ bank: [Discover, Chase] }", "{ bank: Discover }", true)]
    [InlineData("{ bank: Discover }", "{ bank: [Discover, Chase] }", false)]
    [InlineData("{ description: QT }", "{ description: qt }", true)]
    [InlineData("{ description: QT }", "{ description: QT GRILL }", false)]
    [InlineData("{ any: [ { description: QT }, { description: CASEY } ] }", "{ description: QT }", true)]
    [InlineData("{ description: QT }", "{ any: [ { description: QT }, { description: CASEY } ] }", false)]
    [InlineData("{ description: QT }", "{ description: QT, bank: Discover }", true)]
    [InlineData("{ description: QT, bank: Discover }", "{ description: QT }", false)]
    [InlineData("{ description: QT }", "{ all: [ { description: QT }, { not: { description: GRILL } } ] }", true)]
    [InlineData("{ all: [ { description: QT }, { not: { description: GRILL } } ] }", "{ description: QT }", false)]
    public void ShadowingIsConservative(string earlier, string later, bool shadowed)
    {
        var warnings = Warnings($$"""
            rules:
              - name: earlier
                when: {{earlier}}
                then: [ { set_account: Expenses:A } ]
              - name: later
                when: {{later}}
                then: [ { set_account: Expenses:B } ]
            """);

        warnings.Any().Should().Be(shadowed);
    }

    [Fact]
    public void NonStoppingAndDisabledEarlierRulesDoNotShadow()
    {
        Warnings("""
            rules:
              - name: normalize
                when: { description: QT }
                stop: false
                then: [ { set_description: QuikTrip } ]
              - name: off
                enabled: false
                when: { description: QT }
                then: [ { set_account: Expenses:A } ]
              - name: later
                when: { description: QT, amount: { lt: 5 } }
                then: [ { set_account: Expenses:B } ]
            """).Should().BeEmpty();
    }

    [Fact]
    public void ShadowingIsOnlyAWarningSoItNeverBlocksLoading()
    {
        var problems = RuleValidator.Validate(ParseRules("""
            rules:
              - name: a
                when: { description: QT }
                then: [ { set_account: Expenses:A } ]
              - name: b
                when: { description: QT }
                then: [ { set_account: Expenses:B } ]
            """), Banks);

        problems.Should().ContainSingle().Which.Severity.Should().Be(ProblemSeverity.Warning);
    }
}

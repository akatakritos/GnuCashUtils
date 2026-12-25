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
    public void AReversedBetweenIsAnError()
    {
        Validate(R("r", new AmountBetween(10, 5), Acct)).Should().ContainSingle().Which.Message.Should().Contain("reversed");
    }
}

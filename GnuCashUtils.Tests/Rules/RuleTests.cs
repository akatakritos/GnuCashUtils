using AwesomeAssertions;
using GnuCashUtils.Rules;

namespace GnuCashUtils.Tests.Rules;

public class RuleTests
{
    private static readonly string[] Banks = ["Discover", "Chase"];

    [Theory]
    [InlineData("QT 1234 KANSAS CITY", true)]
    [InlineData("the qt store", true)]
    [InlineData("SHELL OIL", false)]
    public void DescriptionIsACaseInsensitiveUnanchoredRegex(string description, bool expected)
        => new Rule { Description = "QT" }.Matches(description, 5, null).Should().Be(expected);

    [Fact]
    public void ARegexCanBeAnchored()
        => new Rule { Description = "^QT" }.Matches("THE QT STORE", 5, null).Should().BeFalse();

    [Theory]
    [InlineData(10, true)]
    [InlineData(5, true)]
    [InlineData(15, true)]
    [InlineData(4.99, false)]
    [InlineData(15.01, false)]
    public void AmountBoundsAreInclusive(double amount, bool expected)
        => new Rule { MinAmount = 5, MaxAmount = 15 }.Matches("x", (decimal)amount, null).Should().Be(expected);

    [Fact]
    public void OnlyOneAmountBoundCanBeSet()
    {
        new Rule { MaxAmount = 10 }.Matches("x", -500, null).Should().BeTrue();
        new Rule { MinAmount = 10 }.Matches("x", 9, null).Should().BeFalse();
    }

    [Fact]
    public void BankMatchesByNameIgnoringCase()
    {
        var rule = new Rule { Bank = "discover" };

        rule.Matches("x", 1, "Discover").Should().BeTrue();
        rule.Matches("x", 1, "Chase").Should().BeFalse();
        rule.Matches("x", 1, null).Should().BeFalse();
        new Rule { Description = "x" }.Matches("x", 1, "Chase").Should().BeTrue("no bank condition means any bank");
    }

    [Fact]
    public void EveryConditionMustHold()
    {
        var rule = new Rule { Description = "QT", MaxAmount = 10, Bank = "Discover" };

        rule.Matches("QT", 5, "Discover").Should().BeTrue();
        rule.Matches("QT", 50, "Discover").Should().BeFalse();
        rule.Matches("QT", 5, "Chase").Should().BeFalse();
        rule.Matches("SHELL", 5, "Discover").Should().BeFalse();
    }

    [Fact]
    public void EditingTheDescriptionTakesEffect()
    {
        var rule = new Rule { Description = "QT" };
        rule.Matches("QT", 1, null).Should().BeTrue();

        rule.Description = "SHELL";

        rule.Matches("QT", 1, null).Should().BeFalse();
    }

    [Fact]
    public void ABadRegexNeverMatches()
        => new Rule { Description = "QT(" }.Matches("QT(", 1, null).Should().BeFalse();

    [Fact]
    public void AGoodRuleHasNoProblems()
        => new Rule { Name = "r", Description = "QT", Bank = "Discover", Account = "Expenses:Gas" }.Validate(Banks).Should().BeEmpty();

    [Fact]
    public void ProblemsAreReportedInPlainWords()
    {
        new Rule { Description = "x", Account = "A" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("needs a name");
        new Rule { Name = "r", Account = "A" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("at least one condition");
        new Rule { Name = "r", Description = "x" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("needs an account");
        new Rule { Name = "r", Description = "QT(", Account = "A" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("not a valid regex");
        new Rule { Name = "r", MinAmount = 10, MaxAmount = 5, Account = "A" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("more than max");
        new Rule { Name = "r", Bank = "Nope", Account = "A" }.Validate(Banks).Should().ContainSingle().Which.Should().Contain("unknown bank 'Nope'");
    }
}

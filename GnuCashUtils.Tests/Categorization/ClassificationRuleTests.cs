using AwesomeAssertions;
using GnuCashUtils.Categorization;

namespace GnuCashUtils.Tests.Categorization;

public class ClassificationRuleTests
{
    [Theory]
    [InlineData("QT 1234 KANSAS CITY MO", 5.00, true)]
    [InlineData("qt 1234 kansas city mo", 5.00, true)]
    [InlineData("SHELL OIL 5678", 5.00, false)]
    public void ItMatchesDescriptionCaseInsensitively(string description, decimal amount, bool expected)
    {
        var rule = new ClassificationRule { Name = "QT snack", Description = "QT", AmountLt = 10, Category = "Expenses:Dining" };
        rule.Matches(description, amount).Should().Be(expected);
    }

    [Fact]
    public void ItRespectsAmountLessThan()
    {
        var rule = new ClassificationRule { Name = "QT snack", Description = "QT", AmountLt = 10, Category = "Expenses:Dining" };
        rule.Matches("QT 1234", 9.99m).Should().BeTrue();
        rule.Matches("QT 1234", 10.00m).Should().BeFalse();
    }

    [Fact]
    public void ItRespectsAmountGreaterThan()
    {
        var rule = new ClassificationRule { Name = "Big purchase", Description = "AMAZON", AmountGt = 100, Category = "Expenses:Shopping" };
        rule.Matches("AMAZON.COM", 150.00m).Should().BeTrue();
        rule.Matches("AMAZON.COM", 50.00m).Should().BeFalse();
    }

    [Fact]
    public void ARuleWithNoAmountConditionMatchesAnyAmount()
    {
        var rule = new ClassificationRule { Name = "QT gas", Description = "QT", Category = "Expenses:Auto:Gas" };
        rule.Matches("QT 1234", 5.00m).Should().BeTrue();
        rule.Matches("QT 1234", 50.00m).Should().BeTrue();
    }

    [Fact]
    public void MatcherReturnsFirstMatchingRuleInOrder()
    {
        List<ClassificationRule> rules =
        [
            new() { Name = "QT snack", Description = "QT", AmountLt = 10, Category = "Expenses:Dining:Quick Service Restaurant" },
            new() { Name = "QT gas", Description = "QT", Category = "Expenses:Auto:Gas" },
        ];

        ClassificationRuleMatcher.Match(rules, "QT 1234", 5.00m)!.Name.Should().Be("QT snack");
        ClassificationRuleMatcher.Match(rules, "QT 1234", 40.00m)!.Name.Should().Be("QT gas");
    }

    [Fact]
    public void MatcherReturnsNullWhenNoRuleMatches()
    {
        List<ClassificationRule> rules = [new() { Name = "QT gas", Description = "QT", Category = "Expenses:Auto:Gas" }];
        ClassificationRuleMatcher.Match(rules, "WHOLE FOODS", 40.00m).Should().BeNull();
    }
}

using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RuleEngineTests
{
    private static RowResult Eval(string whenYaml, string description, decimal amount = 5m, string? bank = null)
    {
        var rules = Compile($"""
            rules:
              - name: r
                when: {whenYaml}
                then:
                  - set_account: Expenses:X
            """);
        return rules.Evaluate(description, amount, bank);
    }

    private static bool Matches(string whenYaml, string description, decimal amount = 5m, string? bank = null)
        => Eval(whenYaml, description, amount, bank).Account == "Expenses:X";

    // ---- leaves ----

    [Theory]
    [InlineData("QT 1234 KANSAS CITY MO", true)]
    [InlineData("qt 1234 kansas city mo", true)]
    [InlineData("SHELL OIL 5678", false)]
    public void DescriptionIsACaseInsensitiveRegex(string description, bool expected)
        => Matches("{ description: \"^QT\\\\b\" }", description).Should().Be(expected);

    [Fact]
    public void DescriptionRegexIsNotAnchoredUnlessAsked()
    {
        Matches("{ description: QT }", "THE QT STORE").Should().BeTrue();
        Matches("{ description: \"^QT\" }", "THE QT STORE").Should().BeFalse();
    }

    [Theory]
    [InlineData("{ amount: { lt: 10 } }", 9.99, true)]
    [InlineData("{ amount: { lt: 10 } }", 10, false)]
    [InlineData("{ amount: { lte: 10 } }", 10, true)]
    [InlineData("{ amount: { gt: 10 } }", 10, false)]
    [InlineData("{ amount: { gt: 10 } }", 10.01, true)]
    [InlineData("{ amount: { gte: 10 } }", 10, true)]
    [InlineData("{ amount: { eq: 10 } }", 10, true)]
    [InlineData("{ amount: { eq: 10 } }", 10.5, false)]
    [InlineData("{ amount: 10 }", 10, true)]
    [InlineData("{ amount: { between: [5, 15] } }", 5, true)]
    [InlineData("{ amount: { between: [5, 15] } }", 15, true)]
    [InlineData("{ amount: { between: [5, 15] } }", 15.01, false)]
    [InlineData("{ amount: { gt: 5, lt: 15 } }", 10, true)]
    [InlineData("{ amount: { gt: 5, lt: 15 } }", 20, false)]
    [InlineData("{ amount: { lt: 0 } }", -3, true)]
    public void AmountOperators(string when, double amount, bool expected)
        => Matches(when, "anything", (decimal)amount).Should().Be(expected);

    [Fact]
    public void BankAcceptsANameOrAList()
    {
        Matches("{ bank: Discover }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ bank: discover }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ bank: Discover }", "x", bank: "Chase").Should().BeFalse();
        Matches("{ bank: [Discover, Chase] }", "x", bank: "Chase").Should().BeTrue();
        Matches("{ bank: Discover }", "x", bank: null).Should().BeFalse();
    }

    [Fact]
    public void ARuleWithoutABankConditionAppliesToAllBanks()
    {
        Matches("{ description: x }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ description: x }", "x", bank: "Chase").Should().BeTrue();
    }

    // ---- combinators ----

    [Fact]
    public void APlainMapIsAnImplicitAll()
    {
        const string when = "{ description: QT, amount: { lt: 10 }, bank: Discover }";
        Matches(when, "QT", 5, "Discover").Should().BeTrue();
        Matches(when, "QT", 50, "Discover").Should().BeFalse();
        Matches(when, "QT", 5, "Chase").Should().BeFalse();
        Matches(when, "SHELL", 5, "Discover").Should().BeFalse();
    }

    [Fact]
    public void AllAnyAndNotNestFreely()
    {
        const string when = """
            { all: [ { bank: Discover }, { description: "^Amazon$" }, { any: [ { amount: { gt: 100 } }, { description: PRIME } ] } ] }
            """;
        // description can only be exactly Amazon so PRIME inside Any can never help; amount decides
        Matches(when, "Amazon", 150, "Discover").Should().BeTrue();
        Matches(when, "Amazon", 50, "Discover").Should().BeFalse();
        Matches(when, "Amazon", 150, "Chase").Should().BeFalse();

        const string negated = "{ all: [ { description: QT }, { not: { description: GRILL } } ] }";
        Matches(negated, "QT 123").Should().BeTrue();
        Matches(negated, "QT GRILL 123").Should().BeFalse();
    }

    [Fact]
    public void AnyMatchesWhenOneBranchDoes()
    {
        const string when = "{ any: [ { description: QT }, { description: CASEY } ] }";
        Matches(when, "casey's").Should().BeTrue();
        Matches(when, "QT").Should().BeTrue();
        Matches(when, "SHELL").Should().BeFalse();
    }

    // ---- actions ----

    [Fact]
    public void ActionsRunInOrderAndLaterOnesOverwriteSingleValuedFields()
    {
        var result = Compile("""
            rules:
              - name: r
                when: { description: x }
                then:
                  - set_account: Expenses:A
                  - set_description: First
                  - set_memo: one
                  - set_account: Expenses:B
                  - set_description: Second
                  - set_memo: two
            """).Evaluate("x", 1, null);

        result.Account.Should().Be("Expenses:B");
        result.Description.Should().Be("Second");
        result.Memo.Should().Be("two");
    }

    [Fact]
    public void TagsAccumulateAcrossActionsAndRules()
    {
        var result = Compile("""
            rules:
              - name: a
                when: { description: x }
                stop: false
                then:
                  - add_tag: car
                  - add_tag: car
              - name: b
                when: { description: x }
                then:
                  - add_tag: trip=ks
                  - set_account: Expenses:A
            """).Evaluate("x", 1, null);

        result.Tags.Should().Equal("car", "trip=ks");
    }

    [Fact]
    public void IgnoreMarksTheRow()
    {
        var result = Compile("""
            rules:
              - name: payment
                when: { description: PAYMENT }
                then:
                  - ignore: true
            """).Evaluate("PAYMENT THANK YOU", 1, null);

        result.Ignore.Should().BeTrue();
        result.Account.Should().BeNull();
    }

    // ---- evaluation order ----

    [Fact]
    public void ARuleThatStopsEndsEvaluation()
    {
        var rules = Compile("""
            rules:
              - name: first
                when: { description: x }
                then: [ { set_account: Expenses:First } ]
              - name: second
                when: { description: x }
                then: [ { set_account: Expenses:Second } ]
            """);

        var result = rules.Evaluate("x", 1, null);

        result.Account.Should().Be("Expenses:First");
        result.Trace.Select(t => t.RuleName).Should().Equal("first");
    }

    [Fact]
    public void StopFalseNormalizesThenALaterRuleSeesTheCleanedDescription()
    {
        var rules = Compile("""
            rules:
              - name: clean Amazon
                when: { description: "^AMAZON" }
                stop: false
                then:
                  - set_description: Amazon
              - name: Amazon shopping
                when: { description: "^Amazon$" }
                then:
                  - set_account: Expenses:Shopping
            """);

        var result = rules.Evaluate("AMAZON.COM/XKJG#129iX", 10, null);

        result.Description.Should().Be("Amazon");
        result.Account.Should().Be("Expenses:Shopping");
        result.Trace.Select(t => t.RuleName).Should().Equal("clean Amazon", "Amazon shopping");
        result.RuleLabel.Should().Be("Rule: clean Amazon, Amazon shopping");
    }

    [Fact]
    public void DisabledRulesAreSkipped()
    {
        var rules = Compile("""
            rules:
              - name: off
                enabled: false
                when: { description: x }
                then: [ { set_account: Expenses:Off } ]
              - name: on
                when: { description: x }
                then: [ { set_account: Expenses:On } ]
            """);

        var result = rules.Evaluate("x", 1, null);

        result.Account.Should().Be("Expenses:On");
        result.Trace.Select(t => t.RuleName).Should().Equal("on");
    }

    [Fact]
    public void WhenNothingMatchesTheResultIsUntouched()
    {
        var result = Compile(PortedRules).Evaluate("WHOLE FOODS", 40, null);

        result.Account.Should().BeNull();
        result.Description.Should().Be("WHOLE FOODS");
        result.Trace.Should().BeEmpty();
        result.RuleLabel.Should().BeNull();
    }

    [Fact]
    public void TheTraceRecordsWhatEachRuleChanged()
    {
        var result = Compile("""
            rules:
              - name: gas
                when: { description: QT }
                then:
                  - set_account: Expenses:Auto:Gas
                  - set_description: QuikTrip
                  - add_tag: car
            """).Evaluate("QT 55", 30, null);

        var entry = result.Trace.Should().ContainSingle().Subject;
        entry.RuleName.Should().Be("gas");
        entry.Changes.Should().Equal("account → Expenses:Auto:Gas", "description → QuikTrip", "tag + car");
    }

    // ---- the rules ported from config.yml keep behaving as before ----

    [Theory]
    [InlineData("QT 1234 KANSAS CITY MO", 5.00, "Expenses:Dining:Quick Service", "gas snack")]
    [InlineData("qt 1234 kansas city mo", 9.99, "Expenses:Dining:Quick Service", "gas snack")]
    [InlineData("CASEYS GENERAL STORE", 5.00, "Expenses:Dining:Quick Service", "gas snack")]
    [InlineData("QT 1234 KANSAS CITY MO", 10.00, "Expenses:Auto:Gas", "QuikTrip gas")]
    [InlineData("QT 1234 KANSAS CITY MO", 40.00, "Expenses:Auto:Gas", "QuikTrip gas")]
    public void PortedRealWorldRulesBehaveAsBefore(string description, double amount, string account, string rule)
    {
        var result = Compile(PortedRules).Evaluate(description, (decimal)amount, null);

        result.Account.Should().Be(account);
        result.RuleLabel.Should().Be($"Rule: {rule}");
    }

    [Fact]
    public void PortedRulesIgnoreOtherMerchants()
        => Compile(PortedRules).Evaluate("SHELL OIL 5678", 5, null).Account.Should().BeNull();

    [Fact]
    public void AmountConditionsOnlyCompareTheValueTheyAreGiven()
    {
        // The engine compares the amount it is handed. Sign normalization happens in the categorizer:
        // see CategorizationScreenViewModelTests.RuleAmountsAreNormalizedBySignConvention
        Compile(PortedRules).Evaluate("QT", -5m, null).Account.Should().Be("Expenses:Dining:Quick Service");
    }
}

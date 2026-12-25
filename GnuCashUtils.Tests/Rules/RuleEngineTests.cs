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
                  - type: set_account
                    account: Expenses:X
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
        => Matches("{ type: description, pattern: \"^QT\\\\b\" }", description).Should().Be(expected);

    [Fact]
    public void DescriptionRegexIsNotAnchoredUnlessAsked()
    {
        Matches("{ type: description, pattern: QT }", "THE QT STORE").Should().BeTrue();
        Matches("{ type: description, pattern: \"^QT\" }", "THE QT STORE").Should().BeFalse();
    }

    [Theory]
    [InlineData("{ type: amount_lt, value: 10 }", 9.99, true)]
    [InlineData("{ type: amount_lt, value: 10 }", 10, false)]
    [InlineData("{ type: amount_lte, value: 10 }", 10, true)]
    [InlineData("{ type: amount_gt, value: 10 }", 10, false)]
    [InlineData("{ type: amount_gt, value: 10 }", 10.01, true)]
    [InlineData("{ type: amount_gte, value: 10 }", 10, true)]
    [InlineData("{ type: amount_eq, value: 10 }", 10, true)]
    [InlineData("{ type: amount_eq, value: 10 }", 10.5, false)]
    [InlineData("{ type: amount_eq, value: 10 }", 10, true)]
    [InlineData("{ type: amount_between, min: 5, max: 15 }", 5, true)]
    [InlineData("{ type: amount_between, min: 5, max: 15 }", 15, true)]
    [InlineData("{ type: amount_between, min: 5, max: 15 }", 15.01, false)]
    [InlineData("{ type: all, conditions: [ { type: amount_gt, value: 5 }, { type: amount_lt, value: 15 } ] }", 10, true)]
    [InlineData("{ type: all, conditions: [ { type: amount_gt, value: 5 }, { type: amount_lt, value: 15 } ] }", 20, false)]
    [InlineData("{ type: amount_lt, value: 0 }", -3, true)]
    public void AmountOperators(string when, double amount, bool expected)
        => Matches(when, "anything", (decimal)amount).Should().Be(expected);

    [Fact]
    public void BankAcceptsANameOrAList()
    {
        Matches("{ type: bank, banks: [Discover] }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ type: bank, banks: [discover] }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ type: bank, banks: [Discover] }", "x", bank: "Chase").Should().BeFalse();
        Matches("{ type: bank, banks: [Discover, Chase] }", "x", bank: "Chase").Should().BeTrue();
        Matches("{ type: bank, banks: [Discover] }", "x", bank: null).Should().BeFalse();
    }

    [Fact]
    public void ARuleWithoutABankConditionAppliesToAllBanks()
    {
        Matches("{ type: description, pattern: x }", "x", bank: "Discover").Should().BeTrue();
        Matches("{ type: description, pattern: x }", "x", bank: "Chase").Should().BeTrue();
    }

    // ---- combinators ----

    [Fact]
    public void APlainMapIsAnImplicitAll()
    {
        const string when = "{ type: all, conditions: [ { type: description, pattern: QT }, { type: amount_lt, value: 10 }, { type: bank, banks: [Discover] } ] }";
        Matches(when, "QT", 5, "Discover").Should().BeTrue();
        Matches(when, "QT", 50, "Discover").Should().BeFalse();
        Matches(when, "QT", 5, "Chase").Should().BeFalse();
        Matches(when, "SHELL", 5, "Discover").Should().BeFalse();
    }

    [Fact]
    public void AllAnyAndNotNestFreely()
    {
        const string when = """
            { type: all, conditions: [ { type: bank, banks: [Discover] }, { type: description, pattern: "^Amazon$" }, { type: any, conditions: [ { type: amount_gt, value: 100 }, { type: description, pattern: PRIME } ] } ] }
            """;
        // description can only be exactly Amazon so PRIME inside Any can never help; amount decides
        Matches(when, "Amazon", 150, "Discover").Should().BeTrue();
        Matches(when, "Amazon", 50, "Discover").Should().BeFalse();
        Matches(when, "Amazon", 150, "Chase").Should().BeFalse();

        const string negated = "{ type: all, conditions: [ { type: description, pattern: QT }, { type: not, condition: { type: description, pattern: GRILL } } ] }";
        Matches(negated, "QT 123").Should().BeTrue();
        Matches(negated, "QT GRILL 123").Should().BeFalse();
    }

    [Fact]
    public void AnyMatchesWhenOneBranchDoes()
    {
        const string when = "{ type: any, conditions: [ { type: description, pattern: QT }, { type: description, pattern: CASEY } ] }";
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
              when:
                type: description
                pattern: x
              then:
              - type: set_account
                account: Expenses:A
              - type: set_description
                description: First
              - type: set_memo
                memo: one
              - type: set_account
                account: Expenses:B
              - type: set_description
                description: Second
              - type: set_memo
                memo: two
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
              stop: false
              when:
                type: description
                pattern: x
              then:
              - type: add_tag
                tag: car
              - type: add_tag
                tag: car
            - name: b
              when:
                type: description
                pattern: x
              then:
              - type: add_tag
                tag: trip=ks
              - type: set_account
                account: Expenses:A
            """).Evaluate("x", 1, null);

        result.Tags.Should().Equal("car", "trip=ks");
    }

    [Fact]
    public void IgnoreMarksTheRow()
    {
        var result = Compile("""
            rules:
            - name: payment
              when:
                type: description
                pattern: PAYMENT
              then:
              - type: ignore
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
              when:
                type: description
                pattern: x
              then:
              - type: set_account
                account: Expenses:First
            - name: second
              when:
                type: description
                pattern: x
              then:
              - type: set_account
                account: Expenses:Second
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
              stop: false
              when:
                type: description
                pattern: ^AMAZON
              then:
              - type: set_description
                description: Amazon
            - name: Amazon shopping
              when:
                type: description
                pattern: ^Amazon$
              then:
              - type: set_account
                account: Expenses:Shopping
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
              when:
                type: description
                pattern: x
              then:
              - type: set_account
                account: Expenses:Off
            - name: on
              when:
                type: description
                pattern: x
              then:
              - type: set_account
                account: Expenses:On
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
              when:
                type: description
                pattern: QT
              then:
              - type: set_account
                account: Expenses:Auto:Gas
              - type: set_description
                description: QuikTrip
              - type: add_tag
                tag: car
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

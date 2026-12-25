using System.Reactive.Concurrency;
using AwesomeAssertions;
using GnuCashUtils.Rules;
using ReactiveUI;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class ConditionTreeTests
{
    private static readonly string[] Banks = ["Discover", "Chase"];

    public ConditionTreeTests() => RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;

    /// <summary>Builds a tree from `when` YAML, the way the editor does for a loaded rule.</summary>
    private static GroupNodeViewModel TreeFor(string whenYaml)
    {
        var condition = Cond(whenYaml);
        var root = new GroupNodeViewModel();
        root.Load(condition is AllCondition all ? all.Conditions : [condition]);
        return root;
    }

    private static Condition Build(GroupNodeViewModel root)
    {
        var built = root.BuildRoot(Banks);
        built.Errors.Should().BeEmpty();
        return built.Condition!;
    }

    private static LeafNodeViewModel Leaf(GroupNodeViewModel group, int index = 0) => (LeafNodeViewModel)group.Children[index];

    // ---- building rows from conditions ----

    [Fact]
    public void ItBuildsOneRowPerLeaf()
    {
        var root = TreeFor("type: all\nconditions:\n- { type: description, pattern: QT|casey }\n- { type: bank, banks: [Discover] }\n- { type: amount_eq, value: 5 }\n");

        root.Children.Cast<LeafNodeViewModel>().Select(l => (l.Field, l.Operator, l.Value)).Should().Equal(
            ("description", "matches", "QT|casey"), ("bank", "is", "Discover"), ("amount", "eq", "5"));
    }

    [Fact]
    public void ABankListBecomesCommaSeparatedNames()
        => Leaf(TreeFor("{ type: bank, banks: [Discover, Chase] }")).Value.Should().Be("Discover, Chase");

    [Fact]
    public void GroupsNestAndNotWrapsItsCondition()
    {
        var root = TreeFor("""
            type: all
            conditions:
              - { type: description, pattern: QT }
              - type: any
                conditions:
                  - { type: amount_gt, value: 100 }
                  - { type: not, condition: { type: description, pattern: GRILL } }
            """);

        // The top-level `all` is the root itself
        root.Children.Should().HaveCount(2);
        var any = root.Children[1].Should().BeOfType<GroupNodeViewModel>().Subject;
        any.Kind.Should().Be("any");
        any.Children.Should().HaveCount(2);
        var not = any.Children[1].Should().BeOfType<GroupNodeViewModel>().Subject;
        not.Kind.Should().Be("not");
        Leaf(not).Value.Should().Be("GRILL");
        any.Children.All(c => c.Parent == any).Should().BeTrue();
    }

    // ---- round trip: yaml -> tree -> condition -> yaml ----

    [Theory]
    [InlineData("{ type: description, pattern: QT }")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT|casey }, { type: amount_lt, value: 10 } ] }")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT|casey }, { type: amount_gt, value: 5 }, { type: amount_lt, value: 15 }, { type: bank, banks: [Discover] } ] }")]
    [InlineData("{ type: amount_between, min: 5, max: 15 }")]
    [InlineData("{ type: bank, banks: [Discover, Chase] }")]
    [InlineData("{ type: not, condition: { type: description, pattern: GRILL } }")]
    [InlineData("{ type: any, conditions: [ { type: description, pattern: QT }, { type: description, pattern: CASEY } ] }")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT }, { type: any, conditions: [ { type: amount_gt, value: 100 }, { type: description, pattern: PRIME } ] } ] }")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: a }, { type: description, pattern: b } ] }")]
    [InlineData("{ type: all, conditions: [ { type: amount_lt, value: 5 }, { type: amount_lt, value: 9 } ] }")]
    [InlineData("{ type: all, conditions: [ { type: description, pattern: QT }, { type: not, condition: { type: all, conditions: [ { type: description, pattern: GRILL }, { type: bank, banks: [Chase] } ] } } ] }")]
    public void ConditionsRoundTripThroughTheTree(string whenYaml)
    {
        var original = Cond(whenYaml);

        var rebuilt = Build(TreeFor(whenYaml));

        Dump(rebuilt).Should().Be(Dump(original));
        CondYaml(rebuilt).Should().Be(CondYaml(original));
    }

    // ---- root semantics ----

    [Fact]
    public void AFlatAndIsAnAllOfItsRows()
    {
        var root = new GroupNodeViewModel();
        root.AddCondition().Value = "QT";
        var amount = root.AddCondition();
        amount.Field = "amount";
        amount.Value = "10";
        var bank = root.AddCondition();
        bank.Field = "bank";
        bank.Value = "Discover";

        var condition = Build(root);

        Dump(condition).Should().Be("all[desc(QT),amount_lt(10),bank(Discover)]");
    }

    [Fact]
    public void TheRootWithOneRowIsThatCondition_AndWithNoneIsNoConditions()
    {
        var root = new GroupNodeViewModel();
        Build(root).Should().BeOfType<AllCondition>().Which.Conditions.Should().BeEmpty();

        root.AddCondition().Value = "QT";
        Build(root).Should().BeOfType<DescriptionCondition>();
    }

    [Fact]
    public void ANestedAllKeepsItsOwnList()
    {
        var root = new GroupNodeViewModel();
        root.AddCondition().Value = "a";
        var inner = root.AddGroup("all");
        inner.AddCondition().Value = "b";
        inner.AddCondition().Value = "c";

        Dump(Build(root)).Should().Be("all[desc(a),all[desc(b),desc(c)]]");
    }

    [Fact]
    public void NotNegatesItsConditionAndSeveralChildrenAreNegatedTogether()
    {
        var root = new GroupNodeViewModel();
        var not = root.AddGroup("not");
        not.AddCondition().Value = "GRILL";
        Dump(Build(root)).Should().Be("not(desc(GRILL))");

        not.AddCondition().Value = "CAFE";
        Dump(Build(root)).Should().Be("not(all[desc(GRILL),desc(CAFE)])");
    }

    [Fact]
    public void AnyKeepsEveryBranch()
    {
        var root = new GroupNodeViewModel();
        var any = root.AddGroup("any");
        any.AddCondition().Value = "a";
        any.AddCondition().Value = "b";

        Dump(Build(root)).Should().Be("any[desc(a),desc(b)]");
    }

    [Fact]
    public void ChangingAGroupsKindChangesTheCondition()
    {
        var root = TreeFor("{ type: any, conditions: [ { type: description, pattern: a }, { type: description, pattern: b } ] }");
        var group = (GroupNodeViewModel)root.Children[0];

        group.Kind = "all";

        Dump(Build(root)).Should().Be("all[desc(a),desc(b)]");
    }

    // ---- leaves ----

    [Theory]
    [InlineData("lt", "10", "", "amount_lt(10)")]
    [InlineData("lte", "10", "", "amount_lte(10)")]
    [InlineData("gt", "-3.5", "", "amount_gt(-3.5)")]
    [InlineData("gte", "0", "", "amount_gte(0)")]
    [InlineData("eq", " 7 ", "", "amount_eq(7)")]
    [InlineData("between", "5", "15", "amount_between(5,15)")]
    public void AmountOperators(string op, string value, string value2, string expected)
    {
        var leaf = LeafNodeViewModel.Create("amount", op, value, value2);

        var built = leaf.Build(Banks);

        built.Errors.Should().BeEmpty();
        Dump(built.Condition!).Should().Be(expected);
    }

    [Theory]
    [InlineData("amount", "lt", "", "", "enter an amount")]
    [InlineData("amount", "lt", "ten", "", "'ten' is not a number")]
    [InlineData("amount", "between", "1", "", "enter the upper amount")]
    [InlineData("amount", "between", "1", "x", "'x' is not a number")]
    [InlineData("description", "matches", "  ", "", "enter a regex")]
    [InlineData("bank", "is", " , ", "", "enter a bank name")]
    public void IncompleteRowsReportWhatIsMissing(string field, string op, string value, string value2, string expected)
    {
        var leaf = LeafNodeViewModel.Create(field, op, value, value2);

        var built = leaf.Build(Banks);

        built.Condition.Should().BeNull();
        built.Errors.Should().ContainSingle().Which.Should().Contain(expected);
        leaf.Error.Should().Contain(expected);
    }

    [Fact]
    public void ABadRegexIsFlaggedOnTheRowButStillBuilds()
    {
        var leaf = LeafNodeViewModel.Create("description", "matches", "QT(");

        var built = leaf.Build(Banks);

        built.Errors.Should().BeEmpty("the rule validator reports it; the row only shows it");
        built.Condition.Should().BeOfType<DescriptionCondition>();
        leaf.Error.Should().Contain("not a valid regex");
    }

    [Fact]
    public void AnUnknownBankIsFlaggedOnTheRowAndAValidOneClearsIt()
    {
        var leaf = LeafNodeViewModel.Create("bank", "is", "Discover, Nowhere");

        leaf.Build(Banks);
        leaf.Error.Should().Contain("unknown bank 'Nowhere'");

        leaf.Value = "chase";
        leaf.Build(Banks);
        leaf.Error.Should().BeEmpty();
    }

    [Fact]
    public void BankNamesAreSplitOnCommasAndTrimmed()
    {
        var built = LeafNodeViewModel.Create("bank", "is", " Discover ,Chase,, ").Build(Banks);

        built.Condition.Should().BeOfType<BankCondition>().Which.Banks.Should().Equal("Discover", "Chase");
    }

    [Fact]
    public void ChangingTheFieldResetsTheOperatorAndValue()
    {
        var leaf = LeafNodeViewModel.Create("amount", "between", "5", "15");
        leaf.IsAmount.Should().BeTrue();
        leaf.IsBetween.Should().BeTrue();
        leaf.AmountOperator.Should().Be("between");
        leaf.AmountOperatorChoices.Select(o => o.Key).Should().Equal("lt", "lte", "gt", "gte", "eq", "between");

        leaf.Field = "bank";

        leaf.Operator.Should().Be("is");
        (leaf.Value, leaf.Value2).Should().Be(("", ""));
        leaf.IsAmount.Should().BeFalse();
        leaf.IsBetween.Should().BeFalse();
        leaf.OperatorLabel.Should().Be("is");
        leaf.AmountOperator.Should().BeNull("the amount picker has nothing to show");

        leaf.Field = "description";
        leaf.Operator.Should().Be("matches");
        leaf.OperatorLabel.Should().Be("matches regex");

        leaf.Field = "amount";
        leaf.Operator.Should().Be("lt");
        leaf.AmountOperator.Should().Be("lt");
    }

    [Fact]
    public void PickingAnAmountOperatorChangesTheOperator_AndNothingSelectedIsIgnored()
    {
        var leaf = LeafNodeViewModel.Create("amount", "gt", "5");

        leaf.AmountOperator = "gte";
        leaf.Operator.Should().Be("gte");

        leaf.AmountOperator = null;
        leaf.Operator.Should().Be("gte");
        Dump(leaf.Build(Banks).Condition!).Should().Be("amount_gte(5)");
    }

    [Fact]
    public void AnAmountOperatorPickedWhileOnAnotherFieldIsIgnored()
    {
        var leaf = LeafNodeViewModel.Create("description", "matches", "x");

        leaf.AmountOperator = "gt";

        leaf.Operator.Should().Be("matches");
    }

    // ---- editing nodes ----

    [Fact]
    public void AddingAndRemovingNodesUpdatesParentsAndTheCondition()
    {
        var root = new GroupNodeViewModel();
        var a = root.AddCondition();
        a.Value = "a";
        var group = root.AddGroup("any");
        var b = group.AddCondition();
        b.Value = "b";
        group.AddCondition().Value = "c";
        a.Parent.Should().BeSameAs(root);
        b.Parent.Should().BeSameAs(group);

        b.RemoveCommand.Execute().Subscribe();
        Dump(Build(root)).Should().Be("all[desc(a),any[desc(c)]]");
        b.Parent.Should().BeNull();

        group.RemoveCommand.Execute().Subscribe();
        Dump(Build(root)).Should().Be("desc(a)");

        root.Children.Should().ContainSingle();
    }

    [Fact]
    public void GroupCommandsAddRows()
    {
        var root = new GroupNodeViewModel();

        root.AddConditionCommand.Execute().Subscribe();
        root.AddAllCommand.Execute().Subscribe();
        root.AddAnyCommand.Execute().Subscribe();
        root.AddNotCommand.Execute().Subscribe();

        root.Children.Select(c => c is GroupNodeViewModel g ? g.Kind : "leaf").Should().Equal("leaf", "all", "any", "not");
    }

    [Fact]
    public void EmptyGroupsBuildButTheValidatorFlagsThem()
    {
        var root = new GroupNodeViewModel();
        root.AddGroup("any");

        var condition = Build(root);

        RuleValidator.Validate([new Rule("r", condition, [new SetAccountAction("A")])], Banks)
            .Should().ContainSingle().Which.Message.Should().Contain("'any' needs at least one condition");
    }

    // ---- change notification ----

    [Fact]
    public void EditsAnywhereInTheTreeAreReportedByTheRoot()
    {
        var root = TreeFor("{ type: all, conditions: [ { type: description, pattern: a }, { type: any, conditions: [ { type: description, pattern: b }, { type: description, pattern: c } ] } ] }");
        var edits = 0;
        root.Edited.Subscribe(_ => edits++);
        var any = (GroupNodeViewModel)root.Children[1];

        Leaf(root).Value = "changed";
        edits.Should().Be(1);

        Leaf(any, 1).Value = "deep";
        edits.Should().Be(2);

        any.Kind = "all";
        edits.Should().Be(3);

        any.AddCondition();
        edits.Should().Be(4);

        any.Children[0].RemoveCommand.Execute().Subscribe();
        edits.Should().Be(5);
    }

    [Fact]
    public void RemovedRowsNoLongerReportEdits()
    {
        var root = new GroupNodeViewModel();
        var leaf = root.AddCondition();
        root.Remove(leaf);
        var edits = 0;
        root.Edited.Subscribe(_ => edits++);

        leaf.Value = "ghost";

        edits.Should().Be(0);
    }

    [Fact]
    public void LoadingReplacesTheRowsAndDetachesTheOldOnes()
    {
        var root = TreeFor("{ type: all, conditions: [ { type: description, pattern: old }, { type: bank, banks: [Discover] } ] }");
        var oldLeaf = Leaf(root);

        root.Load([new DescriptionCondition("new")]);

        root.Children.Should().ContainSingle().Which.Should().BeOfType<LeafNodeViewModel>().Which.Value.Should().Be("new");
        var edits = 0;
        root.Edited.Subscribe(_ => edits++);
        oldLeaf.Value = "ignored";
        edits.Should().Be(0, "rows that were replaced no longer feed the tree");
    }

    [Fact]
    public void AFreshRowFromAConditionIsNotAnEditUntilTheUserChangesIt()
    {
        var leaf = LeafNodeViewModel.Create("amount", "lt", "5");
        var edits = 0;
        leaf.Edited.Subscribe(_ => edits++);

        leaf.Value = "6";

        edits.Should().Be(1);
    }
}

using System.Reactive.Concurrency;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.Rules;

public class RulesScreenTests(ITestOutputHelper output)
{
    private const string RulesYaml = """
        rules:
        - name: gas snack
          note: small purchases at gas stations are usually food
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
        - name: card payment
          note: already entered from the bank-side import
          enabled: false
          when:
            type: description
            pattern: PAYMENT THANK YOU
          then:
          - type: ignore
        """;

    private readonly IMediator _mediator = Substitute.For<IMediator>();

    private (Window Window, RulesScreen Screen, RulesScreenViewModel Vm) BuildScreen()
    {
        var parsed = RuleYaml.Parse(RulesYaml);
        parsed.Problems.Should().BeEmpty();
        var rulesService = Substitute.For<IRulesService>();
        var loaded = new LoadedRules(parsed.Rules, CompiledRules.Compile(parsed.Rules), []);
        rulesService.CurrentRules.Returns(loaded);
        rulesService.Reload().Returns(loaded);

        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig
        {
            Banks =
            [
                new BankConfig { Name = "Discover", Match = @"discover\.csv$", Headers = "{date},{description},{amount}", SignConvention = SignConvention.Credit },
                new BankConfig { Name = "Checking", Match = @"checking\.csv$", SignConvention = SignConvention.Debit },
            ]
        });

        var accounts = new SourceCache<Account, string>(a => a.FullName);
        accounts.AddOrUpdate(
        [
            new Account { Guid = "1", Name = "Quick Service", FullName = "Expenses:Dining:Quick Service" },
            new Account { Guid = "2", Name = "Gas", FullName = "Expenses:Auto:Gas" },
            new Account { Guid = "3", Name = "Shopping", FullName = "Expenses:Shopping" },
        ]);
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(accounts);
        store.AccountTree.Returns(accounts);

        var vm = new RulesScreenViewModel(_mediator, rulesService, config, store, Substitute.For<IToastService>(), new RuleDraftService());
        var screen = new RulesScreen { ViewModel = vm };
        // Real MainWindow gives a screen ~920 wide; this one is wider so the screenshots show the whole editor
        var window = UiTestHelpers.ShowInWindow(screen, 1200, 860);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 3);
        return (window, screen, vm);
    }

    private void Screenshot(Window window, string name) =>
        output.WriteLine($"Screenshot: {window.SaveScreenshot(name)}");

    private static void SelectTab(RulesScreen screen, string tabName)
    {
        var tabs = screen.Find<TabControl>("EditorTabs");
        tabs.SelectedItem = screen.Find<TabItem>(tabName);
        UiTestHelpers.Pump();
    }

    [AvaloniaFact]
    public void TheGridListsRulesInOrderWithSummariesAndDimsDisabledOnes()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("RulesGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 4);
        Screenshot(window, "rules-1-grid-and-edit-form");

        var rows = grid.VisibleRows().Select(r => string.Join(" | ", r.CellTexts().Where(t => t != ""))).ToList();
        rows[0].Should().Contain("gas snack").And.Contain("description ~ /QT|casey/ AND amount < 10").And.Contain("stops");
        rows[1].Should().Contain("account → Expenses:Auto:Gas; description → QuikTrip; tag + car");
        rows[2].Should().Contain("continues");
        rows[3].Should().Contain("card payment").And.Contain("already entered from the bank-side import");

        var opacities = grid.VisibleRows().Select(r => r.GetVisualDescendants().OfType<DataGridCell>().First().Opacity).ToList();
        opacities.Should().Equal(1.0, 1.0, 1.0, 0.5);
    }

    private static IEnumerable<T> InTree<T>(RulesScreen screen) where T : Control =>
        screen.Find<ItemsControl>("WhenTree").GetLogicalDescendants().OfType<T>();

    private static void WaitForRule(RulesScreen screen, string name) =>
        UiTestHelpers.PumpUntil(() => screen.Find<TextBox>("NameBox").Text == name);

    [AvaloniaFact]
    public void SelectingARuleShowsItsConditionAsATreeAndItsActions()
    {
        var (_, screen, vm) = BuildScreen();
        WaitForRule(screen, "gas snack");
        UiTestHelpers.PumpUntil(() => InTree<TextBox>(screen).Any());

        InTree<TextBox>(screen).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).Should().Equal("QT|casey", "10");
        screen.Find<ItemsControl>("ActionsList").GetLogicalDescendants().OfType<AutoCompleteBox>()
            .Should().Contain(a => a.IsVisible && a.Text == "Expenses:Dining:Quick Service");

        vm.SelectedRule = vm.Rules[1];
        WaitForRule(screen, "QuikTrip gas");
        UiTestHelpers.PumpUntil(() => InTree<ComboBox>(screen).Any(c => c.Name == "GroupKind"));

        InTree<ComboBox>(screen).Single(c => c.Name == "GroupKind").SelectedItem.Should().Be("not");
        screen.Find<ItemsControl>("ActionsList").GetLogicalDescendants().OfType<ComboBox>().Select(c => c.SelectedItem)
            .Should().Equal("set_account", "set_description", "add_tag");
        screen.Find<TextBlock>("WhenSummaryText").Text.Should().Contain("NOT description ~ /QT GRILL/");
    }

    [AvaloniaFact]
    public void ANestedConditionIsShownIndentedWithGroupsInTheScreenshot()
    {
        var (window, screen, vm) = BuildScreen();
        WaitForRule(screen, "gas snack");

        vm.SelectedRule!.SetWhen(new AllCondition([
            new BankCondition(["Discover"]),
            new DescriptionCondition("^Amazon$"),
            new AnyCondition([new AmountGreaterThan(100m), new DescriptionCondition("PRIME"), new NotCondition(new DescriptionCondition("GIFT CARD"))]),
        ]));
        UiTestHelpers.PumpUntil(() => InTree<ComboBox>(screen).Count(c => c.Name == "GroupKind") == 2);
        Screenshot(window, "rules-6-condition-tree-nested");

        InTree<ComboBox>(screen).Where(c => c.Name == "GroupKind").Select(c => c.SelectedItem).Should().Equal("any", "not");
        InTree<TextBox>(screen).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t))
            .Should().Equal("Discover", "^Amazon$", "100", "PRIME", "GIFT CARD");
        screen.Find<TextBlock>("WhenSummaryText").Text.Should()
            .Contain("bank = Discover AND description ~ /^Amazon$/ AND (amount > 100 OR description ~ /PRIME/ OR NOT description ~ /GIFT CARD/)");
    }

    [AvaloniaFact]
    public void AddingAConditionAndPickingAFieldUsesTheOperatorsForThatField()
    {
        var (window, screen, vm) = BuildScreen();
        WaitForRule(screen, "gas snack");
        var rule = vm.SelectedRule!;

        screen.Find<Button>("AddConditionButton").Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => rule.Tree.Children.Count == 3);
        UiTestHelpers.PumpUntil(() => InTree<ComboBox>(screen).Count(c => c.Name == "LeafField") == 3);

        var newField = InTree<ComboBox>(screen).Where(c => c.Name == "LeafField").Last();
        newField.SelectedItem = "amount";
        UiTestHelpers.Pump();
        var leaf = (LeafNodeViewModel)rule.Tree.Children[2];
        leaf.Field.Should().Be("amount");
        leaf.Operator.Should().Be("lt", "switching to amount picks its first operator");
        var operatorBox = InTree<ComboBox>(screen).Where(c => c.Name == "LeafOperator").Last();
        UiTestHelpers.PumpUntil(() => operatorBox.SelectedValue is "lt");
        operatorBox.ItemCount.Should().Be(6);

        operatorBox.SelectedValue = "between";
        UiTestHelpers.PumpUntil(() => leaf.Operator == "between");
        UiTestHelpers.PumpUntil(() => InTree<TextBox>(screen).Count(t => t.Name == "LeafValue2" && t.IsVisible) == 1);

        InTree<TextBox>(screen).Where(t => t.Name == "LeafValue").Last().Text = "1";
        InTree<TextBox>(screen).Where(t => t.Name == "LeafValue2").Last().Text = "9";
        UiTestHelpers.PumpUntil(() => rule.WhenSummary.Contains("between"));

        rule.WhenSummary.Should().Contain("amount < 10").And.Contain("amount between 1 and 9");
        Screenshot(window, "rules-7-condition-tree-added-row");
    }

    [AvaloniaFact]
    public void ReorderingFromTheToolbarMovesTheRule()
    {
        var (_, screen, vm) = BuildScreen();
        vm.SelectedRule = vm.Rules[1];
        UiTestHelpers.Pump();

        screen.Find<Button>("MoveUpButton").Command!.Execute(null);
        UiTestHelpers.Pump();

        vm.Rules.Select(r => r.Name).Should().Equal("QuikTrip gas", "gas snack", "clean Amazon", "card payment");
        var grid = screen.Find<DataGrid>("RulesGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().OrderBy(r => r.Bounds.Y).First().CellTexts().Contains("QuikTrip gas"));
        grid.SelectedItem.Should().BeSameAs(vm.Rules[0], "the moved rule stays selected");
    }

    [AvaloniaFact]
    public void TheTestTabShowsTheEvaluationTrace()
    {
        var (window, screen, vm) = BuildScreen();
        SelectTab(screen, "TestTab");

        screen.Find<TextBox>("TestDescriptionBox").Text = "AMAZON.COM*1234";
        screen.Find<TextBox>("TestAmountBox").Text = "40";
        UiTestHelpers.PumpUntil(() => vm.TestTrace.Count == 4);
        Screenshot(window, "rules-3-test-panel");

        var lines = screen.Find<ItemsControl>("TestTraceList").GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        lines.Should().Contain("Fired").And.Contain("clean Amazon").And.Contain("Skipped");
        screen.Find<TextBlock>("TestResultText").Text.Should().Contain("Description: Amazon");
    }

    [AvaloniaFact]
    public void ThePreviewTabShowsHitCountsAndTheRowsEachRuleCaught()
    {
        _mediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<CsvRow>
        {
            new(new DateOnly(2024, 1, 1), "QT 111", 5m),
            new(new DateOnly(2024, 1, 2), "QT 222", 50m),
            new(new DateOnly(2024, 1, 3), "AMAZON.COM*1", 20m),
            new(new DateOnly(2024, 1, 4), "WHOLE FOODS", 80m),
        }));
        var (window, screen, vm) = BuildScreen();
        SelectTab(screen, "PreviewTab");

        vm.PreviewCsvCommand.Execute("/downloads/discover.csv").Subscribe();
        UiTestHelpers.PumpUntil(() => vm.PreviewStats.Count == 5);
        Screenshot(window, "rules-4-csv-preview");

        var stats = screen.Find<DataGrid>("PreviewStatsGrid");
        UiTestHelpers.PumpUntil(() => stats.VisibleRows().Count() == 5);
        var statRows = stats.VisibleRows().Select(r => string.Join("|", r.CellTexts().Where(t => t != ""))).ToList();
        statRows.Should().Contain("gas snack|1").And.Contain("QuikTrip gas|1").And.Contain("clean Amazon|1").And.Contain("(no rule matched)|1");
        screen.Find<TextBlock>("PreviewMessageText").Text.Should().Contain("4 row(s) from Discover");
    }

    [AvaloniaFact]
    public void AddingARuleShowsAnIncompleteRuleWithItsErrors()
    {
        var (window, screen, vm) = BuildScreen();

        screen.Find<Button>("AddRuleButton").Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => screen.Find<TextBox>("NameBox").Text == "new rule");
        Screenshot(window, "rules-5-new-rule");

        screen.Find<TextBlock>("ProblemsText").Text.Should().Contain("needs a value");
        screen.Find<ItemsControl>("ActionsList").GetLogicalDescendants().OfType<AutoCompleteBox>().Should().ContainSingle(a => a.IsVisible);
    }
}

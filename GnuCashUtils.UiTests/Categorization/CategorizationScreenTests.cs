using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.Categorization;

public class CategorizationScreenTests(ITestOutputHelper output)
{
    private static readonly BankConfig Bank = new()
    {
        Name = "Sample",
        Match = @"sample\.csv$",
        Skip = 1,
        Headers = "{date:yyyy-MM-dd},{description},{amount}",
        Account = "Assets:Checking",
    };

    private static readonly Account Checking = new() { Guid = "checking", Name = "Checking", FullName = "Assets:Checking" };
    private static readonly Account Groceries = new() { Guid = "groceries", Name = "Groceries", FullName = "Expenses:Groceries" };
    private static readonly Account Fuel = new() { Guid = "fuel", Name = "Fuel", FullName = "Expenses:Fuel" };
    private static readonly Account Expenses = new()
    {
        Guid = "expenses", Name = "Expenses", FullName = "Expenses", Children = [Groceries, Fuel]
    };
    private static readonly Account Assets = new() { Guid = "assets", Name = "Assets", FullName = "Assets", Children = [Checking] };

    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IConfigService _configService = Substitute.For<IConfigService>();
    private readonly IAccountStore _accountStore = Substitute.For<IAccountStore>();
    private readonly IClassifierBuilder _classifierBuilder = Substitute.For<IClassifierBuilder>();

    private (Window Window, CategorizationScreen Screen, CategorizationScreenViewModel Vm) BuildScreen(string? rulesYaml = null)
    {
        _configService.CurrentConfig.Returns(new AppConfig { Banks = [Bank], Database = "" });

        var accounts = new SourceCache<Account, string>(a => a.FullName);
        accounts.AddOrUpdate([Checking, Groceries, Fuel]);
        var tree = new SourceCache<Account, string>(a => a.FullName);
        tree.AddOrUpdate([Expenses, Assets]);
        _accountStore.Accounts.Returns(accounts);
        _accountStore.AccountTree.Returns(tree);

        var classifier = new NaiveBayesianClassifier(new Tokenizer());
        classifier.Train("Grocery Store", -45m, "Expenses:Groceries");
        classifier.Train("Gas Station", -60m, "Expenses:Fuel");
        // A third category keeps an unseen description below the 0.5 confidence threshold (two would tie at 50%)
        classifier.Train("Payroll Deposit", 2000m, "Income:Salary");
        _classifierBuilder.Status.Returns(Observable.Never<ClassifierBuilder.BuilderStatus>());
        _classifierBuilder.Progress.Returns(Observable.Never<double>());
        _classifierBuilder.Build(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(classifier));

        _mediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<CsvRow>
            {
                new(new DateOnly(2024, 1, 15), "Grocery Store", -45m),
                new(new DateOnly(2024, 1, 16), "Gas Station", -60m),
                new(new DateOnly(2024, 1, 20), "Mystery Vendor", -12m),
            }));

        var rulesService = Substitute.For<IRulesService>();
        var parsedRules = RuleYaml.Parse(rulesYaml ?? "");
        var loadedRules = new LoadedRules(parsedRules.Rules, CompiledRules.Compile(parsedRules.Rules), parsedRules.Problems);
        rulesService.CurrentRules.Returns(loadedRules);
        rulesService.Reload().Returns(loadedRules);
        var vm = new CategorizationScreenViewModel(_mediator, _configService, _accountStore, _classifierBuilder, rulesService);
        var screen = new CategorizationScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        // Accounts arrive through ObserveOn(MainThreadScheduler), i.e. a later dispatcher tick
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 3);
        return (window, screen, vm);
    }

    private void Screenshot(Window window, string name) =>
        output.WriteLine($"Screenshot: {window.SaveScreenshot(name)}");

    [AvaloniaFact]
    public void LoadingACsvFillsTheGridWithClassifiedRows()
    {
        var (window, screen, vm) = BuildScreen();

        var load = vm.LoadCsv("/downloads/sample.csv");
        UiTestHelpers.PumpUntil(() => load.IsCompleted);
        load.IsCompletedSuccessfully.Should().BeTrue();

        var grid = screen.Find<DataGrid>("CsvDataGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);
        Screenshot(window, "categorization-1-loaded");

        var rows = grid.VisibleRows().Select(r => string.Join(" | ", r.CellTexts().Where(t => t != ""))).ToList();
        rows.Should().Contain(r => r.Contains("Grocery Store") && r.Contains("Groceries"));
        rows.Should().Contain(r => r.Contains("Gas Station") && r.Contains("Fuel"));

        // InvalidCount is an [ObservableAsProperty] bound into a StringFormat in XAML
        vm.InvalidCount.Should().Be(1);
        screen.GetLogicalDescendants().OfType<TextBlock>()
            .Should().Contain(t => t.Text == "1 transactions to categorize");
    }

    [AvaloniaFact]
    public void RuleIgnoredRowsAreMarkedAndDoNotCountAsNeedingCategorization()
    {
        var (window, screen, vm) = BuildScreen("""
            rules:
            - name: skip mystery
              when:
                type: description
                pattern: Mystery
              then:
              - type: ignore
            - name: tidy groceries
              stop: false
              when:
                type: description
                pattern: Grocery
              then:
              - type: set_description
                description: Grocery Store (tidied)
            """);

        var load = vm.LoadCsv("/downloads/sample.csv");
        UiTestHelpers.PumpUntil(() => load.IsCompleted);
        load.IsCompletedSuccessfully.Should().BeTrue();

        var grid = screen.Find<DataGrid>("CsvDataGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);
        Screenshot(window, "categorization-rules-ignored-row");

        var rows = grid.VisibleRows().Select(r => string.Join(" | ", r.CellTexts().Where(t => t != ""))).ToList();
        rows.Should().Contain(r => r.Contains("🚫") && r.Contains("Mystery Vendor"));
        rows.Should().Contain(r => r.Contains("Grocery Store (tidied)"));
        vm.InvalidCount.Should().Be(0, "the ignored row needs no account, so nothing is left to categorize");
    }

    [AvaloniaFact]
    public void UnmatchedFileShowsTheErrorDialogUntilDismissed()
    {
        var (window, _, vm) = BuildScreen();

        // The view's WhenActivated registers the ShowError interaction handler that opens the dialog
        var load = vm.LoadCsv("/downloads/unknown-bank.csv");
        UiTestHelpers.PumpUntil(() => window.OwnedWindows.Count == 1);

        var dialog = window.OwnedWindows[0];
        dialog.Title.Should().Be("Error");
        dialog.GetLogicalDescendants().OfType<TextBlock>()
            .Should().Contain(t => t.Text == "No bank configuration matched 'unknown-bank.csv'. Check config.yml.");
        Screenshot(dialog, "categorization-2-error-dialog");
        load.IsCompleted.Should().BeFalse("LoadCsv waits for the dialog to be dismissed");

        var ok = dialog.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == "OK");
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        UiTestHelpers.PumpUntil(() => load.IsCompleted && window.OwnedWindows.Count == 0);
        load.IsCompletedSuccessfully.Should().BeTrue();
        vm.Rows.Should().BeEmpty();
    }

    [AvaloniaFact]
    public void ContextMenuIsBuiltFromTheAccountTree()
    {
        var (_, screen, _) = BuildScreen();
        var grid = screen.Find<DataGrid>("CsvDataGrid");

        // Built by the view from WhenAnyValue(vm => vm.AccountTree), an [ObservableAsProperty]
        UiTestHelpers.PumpUntil(() => grid.ContextMenu != null);

        // First entry is "Create rule from this row...", then a separator, then one entry per root account
        var allItems = grid.ContextMenu!.Items.OfType<MenuItem>().ToList();
        allItems[0].Header.Should().Be("Create rule from this row...");
        var roots = allItems.Skip(1).ToList();
        roots.Select(m => m.Header).Should().Equal("Assets", "Expenses");
        roots[1].Items.OfType<MenuItem>().Select(m => m.Header).Should().Equal("Fuel", "Groceries");
    }
}

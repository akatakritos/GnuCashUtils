using System.Collections.Generic;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;
using ReactiveUI;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Tests.Categorization;

public class CategorizationScreenViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public IMediator MockMediator = Substitute.For<IMediator>();
        public IConfigService MockConfigService = Substitute.For<IConfigService>();
        public IAccountStore MockAccountStore = Substitute.For<IAccountStore>();
        public IClassifierBuilder MockClassifierBuilder = Substitute.For<IClassifierBuilder>();
        public IRulesService MockRulesService = Substitute.For<IRulesService>();

        private LoadedRules _loadedRules = LoadedRules.None;

        private List<CsvRow> _transactions = SampleRows;

        public AppConfig AppConfig = new()
        {
            Banks = [SampleConfig],
            Database = "",
        };

        public Fixture WithTransactions(List<CsvRow> transactions)
        {
            _transactions = transactions;
            return this;
        }

        public Fixture WithBank(BankConfig bankConfig)
        {
            AppConfig.Banks.Add(bankConfig);
            return this;
        }

        public Fixture WithRules(params Rule[] rules)
        {
            _loadedRules = new LoadedRules(rules, []);
            return this;
        }

        public Fixture WithRulesFile(LoadedRules loaded)
        {
            _loadedRules = loaded;
            return this;
        }

        public Fixture WithNoBanks()
        {
            AppConfig.Banks.Clear();
            return this;
        }

        public SourceCache<Account, string> Accounts = new(x => x.FullName);

        public CategorizationScreenViewModel BuildSubject()
        {
            MockMediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(_transactions));

            MockConfigService.CurrentConfig.Returns(AppConfig);
            MockRulesService.Reload().Returns(_ => _loadedRules);

            Accounts.AddOrUpdate(SampleAccounts);
            MockAccountStore.Accounts.Returns(Accounts);
            MockAccountStore.AccountTree.Returns(Accounts);

            MockClassifierBuilder.Status.Returns(Observable.Never<ClassifierBuilder.BuilderStatus>());
            MockClassifierBuilder.Progress.Returns(Observable.Never<double>());
            MockClassifierBuilder.Build(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(BuildClassifier()));

            var vm = new CategorizationScreenViewModel(MockMediator, MockConfigService, MockAccountStore,
                MockClassifierBuilder, MockRulesService);
            vm.ShowError.RegisterHandler(ctx => ctx.SetOutput(Unit.Default));
            vm.Activator.Activate();
            return vm;
        }


        public static readonly BankConfig SampleConfig = new()
        {
            Name = "Sample",
            Match = @"sample\.csv$",
            Skip = 1,
            Headers = "{date:yyyy-MM-dd},{description},{amount}",
            Account = "Expenses:Groceries"
        };

        private static readonly List<CsvRow> SampleRows =
        [
            new(new DateOnly(2024, 1, 15), "Grocery Store", -45.00m),
            new(new DateOnly(2024, 1, 16), "Gas Station", -60.00m),
            new(new DateOnly(2024, 1, 20), "Salary", 3000.00m),
        ];

        private static readonly List<Account> SampleAccounts =
        [
            new Account() { Guid = "groceries-guid", FullName = "Expenses:Groceries" }
        ];

        /// <summary>
        /// Returns a classifier trained so "Grocery Store" predicts "Expenses:Groceries"
        /// while "Gas Station" and "Salary" predict accounts not present in SampleAccounts.
        /// </summary>
        private static NaiveBayesianClassifier BuildClassifier()
        {
            var classifier = new NaiveBayesianClassifier(new Tokenizer());
            classifier.Train("Grocery Store", -45.00m, "Expenses:Groceries");
            classifier.Train("Gas Station", -60.00m, "Expenses:Fuel");
            classifier.Train("Salary", 3000.00m, "Income:Salary");
            return classifier;
        }
    }


    [Fact]
    public async Task ItPopulatesRowsFromHandlerResult()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        vm.Rows.Should().HaveCount(3);
        vm.Rows[0].Date.Should().Be(new DateOnly(2024, 1, 15));
        vm.Rows[0].Description.Should().Be("Grocery Store");
        vm.Rows[0].Amount.Should().Be(-45.00m);
    }

    [Fact]
    public async Task ItSendsCorrectRequestToHandler()
    {
        var vm = _fixture.BuildSubject();
        var path = Fixtures.File("sample.csv");
        await vm.LoadCsv(path, TestContext.Current.CancellationToken);

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<ParseCsvRequest>(r => r.FilePath == path && r.Config == _fixture.AppConfig.Banks[0]),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ItSetsCsvFilePath()
    {
        var vm = _fixture.BuildSubject();
        var path = Fixtures.File("sample.csv");
        await vm.LoadCsv(path, TestContext.Current.CancellationToken);

        vm.CsvFilePath.Should().Be(path);
    }

    [Fact]
    public async Task ItShowsErrorAndDoesNotLoadWhenNoBankConfigMatches()
    {
        var vm = _fixture.WithNoBanks().BuildSubject();
        string? errorMessage = null;
        vm.ShowError.RegisterHandler(ctx =>
        {
            errorMessage = ctx.Input;
            ctx.SetOutput(Unit.Default);
        });

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        vm.Rows.Should().BeEmpty();
        errorMessage.Should().Contain("sample.csv");
    }

    [Fact]
    public async Task FilteringMaintainsOriginalOrder()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        // "Grocery Store" is predicted to a known account → valid; others predict unknown accounts → invalid
        vm.Rows[0].Description.Should().Be("Grocery Store");
        vm.Rows[1].Description.Should().Be("Gas Station");
        vm.Rows[2].Description.Should().Be("Salary");

        vm.ShowOnlyErrors = true;
        vm.Rows.Should().HaveCount(2);

        vm.ShowOnlyErrors = false;
        vm.Rows.Should().HaveCount(3);
        vm.Rows[0].Description.Should().Be("Grocery Store");
        vm.Rows[1].Description.Should().Be("Gas Station");
        vm.Rows[2].Description.Should().Be("Salary");
    }

    [Fact]
    public async Task Filtering()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);
        vm.Rows.Should().HaveCount(3);

        vm.ShowOnlyErrors = true;
        vm.Rows.Should().HaveCount(2);

        vm.ShowOnlyErrors = false;
        vm.Rows.Should().HaveCount(3);
    }

    [Fact]
    public async Task ItAppliesClassifierPredictionWhenLoadingCsv()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        var groceryRow = vm.Rows.Single(r => r.Description == "Grocery Store");
        groceryRow.SelectedAccount.Should().NotBeNull();
        groceryRow.SelectedAccount!.FullName.Should().Be("Expenses:Groceries");
        groceryRow.IsValid.Should().BeTrue();

        vm.Rows.Where(r => r.Description != "Grocery Store").Should().OnlyContain(r => !r.IsValid);

        vm.Rows.Count(x => !x.IsValid).Should().Be(2);
        vm.InvalidCount.Should().Be(2);
    }

    [Fact]
    public async Task ARuleMatchOverridesTheClassifierPrediction()
    {
        var vm = _fixture.WithRules(new Rule { Name = "Gas Station Override", Description = "Gas Station", Account = "Expenses:Groceries" })
            .BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        var gasRow = vm.Rows.Single(r => r.Description == "Gas Station");
        gasRow.SelectedAccount!.FullName.Should().Be("Expenses:Groceries");
        gasRow.Confidence.Should().Be(1.0);
        gasRow.IgnoredLabel.Should().Be("Rule: Gas Station Override");
    }

    [Fact]
    public async Task TheFirstMatchingRuleWinsAndCanRenameTheRow()
    {
        var vm = _fixture.WithRules(
            new Rule { Name = "first", Description = "GAS", Account = "Expenses:Groceries", NewDescription = "Gas" },
            new Rule { Name = "second", Description = "GAS", Account = "Expenses:Other" }).BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        var row = vm.Rows.Single(r => r.Description == "Gas");
        row.IgnoredLabel.Should().Be("Rule: first");
        row.SelectedAccount!.FullName.Should().Be("Expenses:Groceries");
    }

    [Fact]
    public async Task RuleAmountsAreMoneySpentWhateverTheBanksSignConvention()
    {
        // The sample bank is a debit bank: the CSV shows money spent as negative, rules see it as positive
        var vm = _fixture.WithRules(new Rule { Name = "big", MinAmount = 50, Account = "Expenses:Groceries" }).BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        vm.Rows.Where(r => r.IgnoredLabel == "Rule: big").Select(r => r.Description).Should().Equal("Gas Station");
    }

    [Fact]
    public async Task ARuleReferencingAnUnknownAccountWarnsAndLeavesTheRowUnassigned()
    {
        var vm = _fixture.WithRules(new Rule { Name = "Typo Rule", Description = "Gas Station", Account = "Expenses:Automobile:Gass" })
            .BuildSubject();
        string? warning = null;
        vm.ShowError.RegisterHandler(ctx =>
        {
            warning = ctx.Input;
            ctx.SetOutput(Unit.Default);
        });

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        warning.Should().Contain("Typo Rule").And.Contain("Expenses:Automobile:Gass");
        var gasRow = vm.Rows.Single(r => r.Description == "Gas Station");
        gasRow.SelectedAccount.Should().BeNull();
        gasRow.IsValid.Should().BeFalse();
        gasRow.IgnoredLabel.Should().Contain("Typo Rule").And.Contain("Expenses:Automobile:Gass");
    }

    [Fact]
    public async Task AFileThatCouldNotBeLoadedIsReported()
    {
        var vm = _fixture.WithRulesFile(new LoadedRules([], ["rules.yml is not valid: oops"])).BuildSubject();
        string? warning = null;
        vm.ShowError.RegisterHandler(ctx =>
        {
            warning = ctx.Input;
            ctx.SetOutput(Unit.Default);
        });

        await vm.LoadCsv(Fixtures.File("sample.csv"), TestContext.Current.CancellationToken);

        warning.Should().Contain("rules.yml is not valid: oops");
    }
}

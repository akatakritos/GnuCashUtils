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
        public IRuleDraftService MockRuleDrafts = Substitute.For<IRuleDraftService>();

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

        /// <summary>Rules for this test, written as rules.yml content.</summary>
        public Fixture WithRules(string yaml)
        {
            var parsed = RuleYaml.Parse(yaml);
            parsed.HasErrors.Should().BeFalse(string.Join("; ", parsed.Problems));
            _loadedRules = new LoadedRules(parsed.Rules, CompiledRules.Compile(parsed.Rules), parsed.Problems);
            return this;
        }

        public Fixture WithLoadedRules(LoadedRules rules)
        {
            _loadedRules = rules;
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
            MockRulesService.CurrentRules.Returns(_ => _loadedRules);
            MockRulesService.Reload().Returns(_ => _loadedRules);

            Accounts.AddOrUpdate(SampleAccounts);
            MockAccountStore.Accounts.Returns(Accounts);
            MockAccountStore.AccountTree.Returns(Accounts);

            MockClassifierBuilder.Status.Returns(Observable.Never<ClassifierBuilder.BuilderStatus>());
            MockClassifierBuilder.Progress.Returns(Observable.Never<double>());
            MockClassifierBuilder.Build(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(BuildClassifier()));

            var vm = new CategorizationScreenViewModel(MockMediator, MockConfigService, MockAccountStore,
                MockClassifierBuilder, MockRulesService, MockRuleDrafts);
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
        await vm.LoadCsv(Fixtures.File("sample.csv"));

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
        await vm.LoadCsv(path);

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<ParseCsvRequest>(r => r.FilePath == path && r.Config == _fixture.AppConfig.Banks[0]),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ItSetsCsvFilePath()
    {
        var vm = _fixture.BuildSubject();
        var path = Fixtures.File("sample.csv");
        await vm.LoadCsv(path);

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

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        vm.Rows.Should().BeEmpty();
        errorMessage.Should().Contain("sample.csv");
    }

    [Fact]
    public async Task FilteringMaintainsOriginalOrder()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"));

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
        await vm.LoadCsv(Fixtures.File("sample.csv"));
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
        await vm.LoadCsv(Fixtures.File("sample.csv"));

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
        var vm = _fixture.WithRules("""
            rules:
            - name: Gas Station Override
              when:
                type: description
                pattern: Gas Station
              then:
              - type: set_account
                account: Expenses:Groceries
            """).BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        var gasRow = vm.Rows.Single(r => r.Description == "Gas Station");
        gasRow.SelectedAccount.Should().NotBeNull();
        gasRow.SelectedAccount!.FullName.Should().Be("Expenses:Groceries");
        gasRow.Confidence.Should().Be(1.0);
        gasRow.IgnoredLabel.Should().Be("Rule: Gas Station Override");
    }

    [Fact]
    public async Task ARuleReferencingAnUnknownAccountWarnsAndLeavesTheRowUnassigned()
    {
        var vm = _fixture.WithRules("""
            rules:
            - name: Typo Rule
              when:
                type: description
                pattern: Gas Station
              then:
              - type: set_account
                account: Expenses:Automobile:Gass
            """).BuildSubject();

        string? warning = null;
        vm.ShowError.RegisterHandler(ctx =>
        {
            warning = ctx.Input;
            ctx.SetOutput(Unit.Default);
        });

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        warning.Should().Contain("Typo Rule").And.Contain("Expenses:Automobile:Gass");

        var gasRow = vm.Rows.Single(r => r.Description == "Gas Station");
        gasRow.SelectedAccount.Should().BeNull();
        gasRow.IsValid.Should().BeFalse();
        gasRow.IgnoredLabel.Should().Contain("Typo Rule").And.Contain("Expenses:Automobile:Gass");
    }

    [Fact]
    public async Task RuleDescriptionAndMemoReachTheRow()
    {
        var vm = _fixture.WithRules("""
            rules:
            - name: tidy
              when:
                type: description
                pattern: ^Grocery
              then:
              - type: set_account
                account: Expenses:Groceries
              - type: set_description
                description: Corner Grocer
              - type: set_memo
                memo: weekly shop
              - type: add_tag
                tag: food
              - type: add_tag
                tag: weekly=1
            """).BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        var row = vm.Rows[0];
        row.Description.Should().Be("Corner Grocer");
        row.Memo.Should().Be("weekly shop");
        row.Tags.Should().Equal(new Tag("food"), new Tag("weekly", "1"));
        row.IsManuallyEdited.Should().BeFalse();
    }

    [Fact]
    public async Task ANormalizingRuleThatDoesNotStopLetsTheClassifierCategorizeTheCleanedRow()
    {
        var vm = _fixture.WithRules("""
            rules:
            - name: clean
              stop: false
              when:
                type: description
                pattern: ^Groc
              then:
              - type: set_description
                description: Grocery Store
            """).BuildSubject();
        _fixture.Accounts.AddOrUpdate(new Account { Guid = "fuel", FullName = "Expenses:Fuel" });

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        // Description was rewritten by the rule; the classifier then filled in the account from the cleaned text
        var row = vm.Rows[0];
        row.Description.Should().Be("Grocery Store");
        row.SelectedAccount!.FullName.Should().Be("Expenses:Groceries");
        row.Confidence.Should().BeLessThan(1.0);
    }

    [Fact]
    public async Task IgnoredRowsAreMarkedValidAndExcludedFromTheSavedCsv()
    {
        var vm = _fixture.WithRules("""
            rules:
            - name: skip salary
              when:
                type: description
                pattern: Salary
              then:
              - type: ignore
            """).BuildSubject();
        IReadOnlyList<CategorizationRowViewModel>? written = null;
        _fixture.MockMediator.Send(Arg.Do<WriteCsv>(w => written = w.Transactions), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        await vm.LoadCsv(Fixtures.File("sample.csv"));

        var salary = vm.Rows.Single(r => r.Description == "Salary");
        salary.IsIgnored.Should().BeTrue();
        salary.IsValid.Should().BeTrue();
        salary.StatusIcon.Should().Be("🚫");
        // grocery is categorized and salary ignored, so only the gas row still needs attention
        vm.InvalidCount.Should().Be(1);

        vm.Rows.Single(r => r.Description == "Gas Station").SelectedAccount = _fixture.Accounts.Items.First();
        vm.InvalidCount.Should().Be(0);
        await vm.SaveCommand.Execute();

        written.Should().NotBeNull();
        written!.Select(r => r.Description).Should().Equal("Grocery Store", "Gas Station");
    }

    [Fact]
    public async Task RuleAmountsAreNormalizedBySignConvention()
    {
        // "debit" banks report money received as positive: a $60 purchase arrives as -60 but a rule sees 60
        CategorizationScreenViewModel.RuleAmount(-60m, new BankConfig { SignConvention = SignConvention.Debit }).Should().Be(60m);
        // "credit" banks report purchases as positive, which is already what rules see
        CategorizationScreenViewModel.RuleAmount(60m, new BankConfig { SignConvention = SignConvention.Credit }).Should().Be(60m);

        var vm = _fixture.WithRules("""
            rules:
            - name: big spend
              when:
                type: amount_gt
                value: 50
              then:
              - type: set_account
                account: Expenses:Groceries
            """).BuildSubject();

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        // sample bank is Debit: -60 (gas) is a 60 spend and matches; 3000 salary (money received) does not
        vm.Rows.Single(r => r.Description == "Gas Station").Confidence.Should().Be(1.0);
        vm.Rows.Single(r => r.Description == "Salary").Confidence.Should().BeLessThan(1.0);
        vm.Rows.Single(r => r.Description == "Grocery Store").IgnoredLabel.Should().BeNull();
    }

    [Fact]
    public async Task RulesProblemsAreReportedThroughShowError()
    {
        var vm = _fixture.WithLoadedRules(LoadedRules.None with
        {
            Problems = [RuleProblem.Error("bad", "description 'x(' is not a valid regex")]
        }).BuildSubject();
        var messages = new List<string>();
        vm.ShowError.RegisterHandler(ctx =>
        {
            messages.Add(ctx.Input);
            ctx.SetOutput(Unit.Default);
        });

        await vm.LoadCsv(Fixtures.File("sample.csv"));

        messages.Should().ContainSingle().Which.Should().Contain("rules.yml").And.Contain("not a valid regex")
            .And.Contain("last valid rules");
    }

    [Fact]
    public async Task CreateRuleFromRowAsksTheEditorForADraftWithTheRowsDescriptionAndAccount()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"));
        var row = vm.Rows.Single(r => r.Description == "Grocery Store");

        vm.CreateRuleFromRow(row);

        _fixture.MockRuleDrafts.Received(1).Request(new RuleDraft("Grocery\\ Store", "Expenses:Groceries"));
    }

    [Fact]
    public async Task CreateRuleFromAnUncategorizedRowHasNoAccount()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCsv(Fixtures.File("sample.csv"));

        vm.CreateRuleFromRow(vm.Rows.Single(r => r.Description == "Salary"));

        _fixture.MockRuleDrafts.Received(1).Request(new RuleDraft("Salary", null));
    }
}

using System.Reactive.Concurrency;
using System.Reactive.Linq;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;
using ReactiveUI;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Tests.Rules;

public class RulesScreenViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public IMediator MockMediator = Substitute.For<IMediator>();
        public IRulesService MockRulesService = Substitute.For<IRulesService>();
        public IConfigService MockConfigService = Substitute.For<IConfigService>();
        public IAccountStore MockAccountStore = Substitute.For<IAccountStore>();
        public IToastService MockToasts = Substitute.For<IToastService>();
        public SourceCache<Account, string> Accounts = new(x => x.FullName);

        private LoadedRules _onDisk = new(
        [
            new Rule { Name = "gas snack", Description = "QT|casey", MaxAmount = 10, Account = "Expenses:Dining" },
            new Rule { Name = "QuikTrip gas", Description = "QT|casey", Bank = "Discover", Account = "Expenses:Gas", NewDescription = "QuikTrip" },
            new Rule { Name = "big", MinAmount = 100, Account = "Expenses:Gas" },
        ], []);

        public Fixture WithOnDisk(LoadedRules loaded)
        {
            _onDisk = loaded;
            return this;
        }

        public RulesScreenViewModel BuildSubject()
        {
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;

            MockRulesService.Reload().Returns(_ => _onDisk);
            MockRulesService.CurrentRules.Returns(_ => _onDisk);
            MockConfigService.CurrentConfig.Returns(new AppConfig { Banks = [new BankConfig { Name = "Discover" }, new BankConfig { Name = "Chase" }] });
            Accounts.AddOrUpdate(
            [
                new Account { Guid = "1", FullName = "Expenses:Dining" },
                new Account { Guid = "2", FullName = "Expenses:Gas" },
            ]);
            MockAccountStore.Accounts.Returns(Accounts);
            MockAccountStore.AccountTree.Returns(Accounts);

            return new RulesScreenViewModel(MockMediator, MockRulesService, MockConfigService, MockAccountStore, MockToasts);
        }
    }

    private static string[] Names(RulesScreenViewModel vm) => vm.Rules.Select(r => r.Name).ToArray();

    private static async Task Run(ReactiveCommand<Unit, Unit> command) => await command.Execute();

    [Fact]
    public void ItListsTheRulesInOrderAndStartsClean()
    {
        var vm = _fixture.BuildSubject();

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "big");
        vm.Rules[0].MaxAmount.Should().Be("10");
        vm.Rules[1].Bank.Should().Be("Discover");
        vm.IsDirty.Should().BeFalse();
        vm.HasProblems.Should().BeFalse();
        vm.SelectedRule.Should().BeSameAs(vm.Rules[0]);
    }

    [Fact]
    public void EachRowReadsAsASentence()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[0].Summary.Should().Be("when description matches QT|casey and amount ≤ 10 then set account to Expenses:Dining");
        vm.Rules[1].Summary.Should().Be("when description matches QT|casey and bank is Discover then set account to Expenses:Gas and description to QuikTrip");
        vm.Rules[2].Summary.Should().Be("when amount ≥ 100 then set account to Expenses:Gas");
    }

    [Fact]
    public void TheSummaryFollowsEdits()
    {
        var vm = _fixture.BuildSubject();
        var row = vm.Rules[0];
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.MinAmount = "5";
        row.Account = "";

        changed.Should().Contain("Summary");
        row.Summary.Should().Be("when description matches QT|casey and amount is between 5 and 10 then set account to (no account)");
        new RuleRowViewModel().Summary.Should().Be("when (no conditions) then set account to (no account)");
    }

    [Fact]
    public void TheBankChoicesStartWithBlankForAnyBank()
        => _fixture.BuildSubject().BankChoices.Should().Equal("", "Discover", "Chase");

    [Fact]
    public void EditingMarksDirtyAndRestoringTheValueIsNotDirty()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[0].Name = "renamed";
        vm.IsDirty.Should().BeTrue();

        vm.Rules[0].Name = "gas snack";
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task AddingAppendsAUniquelyNamedRuleAndSelectsIt()
    {
        var vm = _fixture.BuildSubject();

        await Run(vm.AddRuleCommand);
        await Run(vm.AddRuleCommand);

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "big", "new rule", "new rule 2");
        vm.SelectedRule.Should().BeSameAs(vm.Rules[4]);
        vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task DeletingSelectsTheNeighbor()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];

        await Run(vm.DeleteRuleCommand);

        Names(vm).Should().Equal("gas snack", "big");
        vm.SelectedRule.Should().BeSameAs(vm.Rules[1]);
        vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task MovingChangesThePriorityOrderAndKeepsTheSelection()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];

        await Run(vm.MoveUpCommand);
        Names(vm).Should().Equal("QuikTrip gas", "gas snack", "big");
        vm.SelectedRule!.Name.Should().Be("QuikTrip gas");
        vm.MoveUpCommand.CanExecute.FirstAsync().Wait().Should().BeFalse("it is at the top");

        await Run(vm.MoveDownCommand);
        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "big");
        vm.IsDirty.Should().BeFalse("back in the original order");
    }

    [Theory]
    [InlineData("", "needs a name")]
    [InlineData("gas snack", "the name is used by another rule")]
    public void NamesMustBeSetAndUnique(string name, string expected)
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[2].Name = name;

        vm.Rules[2].Problems.Should().Contain(expected);
        vm.HasProblems.Should().BeTrue();
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
    }

    [Fact]
    public void ABadAmountABadRegexAnUnknownBankAndAnUnknownAccountAreAllReportedOnTheRow()
    {
        var vm = _fixture.BuildSubject();
        var row = vm.Rules[0];

        row.MinAmount = "ten";
        row.Description = "QT(";
        row.Bank = "Nowhere";
        row.Account = "Expenses:Typo";

        row.Problems.Should().Contain("min amount 'ten' is not a number")
            .And.Contain("not a valid regex")
            .And.Contain("unknown bank 'Nowhere'")
            .And.Contain("'Expenses:Typo' is not in the chart of accounts");
        vm.Rules[1].Problems.Should().BeEmpty("only the broken row is flagged");
    }

    [Fact]
    public void ARuleNeedsAConditionAndAnAccount()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[0].Description = "";
        vm.Rules[0].MaxAmount = "";
        vm.Rules[1].Account = "";

        vm.Rules[0].Problems.Should().Contain("at least one condition");
        vm.Rules[1].Problems.Should().Contain("needs an account");
    }

    [Fact]
    public void FixingTheProblemsClearsThem()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[0].MinAmount = "ten";
        vm.HasProblems.Should().BeTrue();

        vm.Rules[0].MinAmount = "5";

        vm.HasProblems.Should().BeFalse();
        vm.Rules[0].Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task SavingWritesTheRulesInOrderAndClearsTheDirtyFlag()
    {
        _fixture.MockMediator.Send(Arg.Any<SaveRules>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var vm = _fixture.BuildSubject();
        vm.Rules[0].MinAmount = "1.5";
        vm.Rules[1].NewDescription = "";
        vm.Rules[0].Bank = "Chase";

        await Run(vm.SaveCommand);

        var saved = _fixture.MockMediator.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<SaveRules>().Single().Rules;
        saved.Select(r => r.Name).Should().Equal("gas snack", "QuikTrip gas", "big");
        saved[0].MinAmount.Should().Be(1.5m);
        saved[0].Bank.Should().Be("Chase");
        saved[1].NewDescription.Should().BeNull("blank means unset");
        vm.IsDirty.Should().BeFalse();
        _fixture.MockToasts.Received().Show(Arg.Is<string>(m => m.Contains("Saved 3")), Arg.Any<ToastKind>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>());
    }

    [Fact]
    public void SavingIsOnlyPossibleWhenThereAreChanges()
    {
        var vm = _fixture.BuildSubject();
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();

        vm.Rules[0].Name = "renamed";

        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeTrue();
    }

    [Fact]
    public async Task ReloadDiscardsEdits()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[0].Name = "my edit";

        await Run(vm.ReloadCommand);

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "big");
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void ABrokenFileOnDiskIsReportedAlongsideTheLastGoodRules()
    {
        var vm = _fixture.WithOnDisk(new LoadedRules([new Rule { Name = "kept", Description = "x", Account = "Expenses:Gas" }], ["rules.yml is not valid: oops"]))
            .BuildSubject();

        vm.DiskProblems.Should().Contain("rules.yml is not valid: oops");
        Names(vm).Should().Equal("kept");
    }

    [Fact]
    public void NoRulesIsAFineStartingPoint()
    {
        var vm = _fixture.WithOnDisk(LoadedRules.None).BuildSubject();

        vm.Rules.Should().BeEmpty();
        vm.SelectedRule.Should().BeNull();
        vm.IsDirty.Should().BeFalse();
    }
}

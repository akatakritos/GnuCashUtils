using System.Reactive.Concurrency;
using System.Reactive.Linq;
using AwesomeAssertions;
using GnuCashUtils.Reporting.ExpensesReport;
using GnuCashUtils.Reporting.Shared;
using GnuCashUtils.Tests.Reporting.Shared;
using MediatR;
using NSubstitute;
using ReactiveUI;

namespace GnuCashUtils.Tests.Reporting.ExpensesReport;

public class ExpensesReportViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public static readonly ReportAccount Groceries = new("g", "Groceries", "Expenses:Food:Groceries", "EXPENSE");
        public static readonly ReportAccount Rent = new("rent", "Rent", "Expenses:Housing:Rent", "EXPENSE");

        public IMediator MockMediator = Substitute.For<IMediator>();
        public DateTime Today = new(2026, 12, 24);
        public List<ReportAccount> Accounts = [Groceries, Rent];
        public ExecuteExpensesReport? Sent;
        public FetchReportAccounts? Fetched;

        public ExpensesReportViewModel BuildSubject()
        {
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
            MockMediator.Send(Arg.Any<FetchReportAccounts>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Fetched = call.Arg<FetchReportAccounts>();
                    return Task.FromResult(Accounts);
                });
            MockMediator.Send(Arg.Any<ExecuteExpensesReport>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Sent = call.Arg<ExecuteExpensesReport>();
                    return Task.FromResult<ExpensesReportData>(null!);
                });

            var vm = new ExpensesReportViewModel(MockMediator, new TestClock(Today));
            vm.Activator.Activate();
            return vm;
        }
    }

    [Fact]
    public void LoadsTheExpenseAccountsAndSelectsAllOfThem()
    {
        var vm = _fixture.BuildSubject();

        _fixture.Fetched!.AccountTypes.Should().Equal("EXPENSE");
        vm.Accounts.Items.Should().HaveCount(2);
        vm.Accounts.SelectedAccounts.Should().BeEquivalentTo(_fixture.Accounts);
    }

    [Fact]
    public void DefaultsToLastMonthComparedWithThePreviousPeriod()
    {
        var vm = _fixture.BuildSubject();

        vm.Range.From.Should().Be(new DateTime(2026, 11, 1));
        vm.Range.To.Should().Be(new DateTime(2026, 11, 30));
        vm.SelectedCompare.Mode.Should().Be(CompareMode.PreviousPeriod);
        vm.GroupByCategory.Should().BeTrue();
    }

    [Fact]
    public void OffersThreeWaysToCompare()
    {
        var vm = _fixture.BuildSubject();

        vm.CompareOptions.Select(o => o.Mode).Should().Equal(CompareMode.PreviousPeriod, CompareMode.SamePeriodLastYear, CompareMode.None);
    }

    [Fact]
    public async Task RunningSendsTheChoices()
    {
        var vm = _fixture.BuildSubject();
        vm.Range.LastYearCommand.Execute().Subscribe(_ => { });
        vm.SelectedCompare = vm.CompareOptions[1];
        vm.GroupByCategory = false;
        vm.Accounts.Items.Single(i => i.Account == Fixture.Rent).IsSelected = false;

        await vm.ExecuteCommand.Execute();

        var sent = _fixture.Sent!;
        sent.From.Should().Be(new DateOnly(2025, 1, 1));
        sent.To.Should().Be(new DateOnly(2025, 12, 31));
        sent.AccountGuids.Should().Equal("g");
        sent.Compare.Should().Be(CompareMode.SamePeriodLastYear);
        sent.GroupByCategory.Should().BeFalse();
    }

    [Fact]
    public void CanRunStraightAway()
    {
        var vm = _fixture.BuildSubject();
        var canExecute = false;
        vm.ExecuteCommand.CanExecute.Subscribe(x => canExecute = x);

        canExecute.Should().BeTrue();
    }

    [Fact]
    public void CannotRunWhenTheStartIsAfterTheEnd()
    {
        var vm = _fixture.BuildSubject();
        var canExecute = true;
        vm.ExecuteCommand.CanExecute.Subscribe(x => canExecute = x);

        vm.Range.From = new DateTime(2026, 6, 1);
        vm.Range.To = new DateTime(2026, 1, 1);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public void CannotRunWithNoAccountsSelected()
    {
        var vm = _fixture.BuildSubject();
        var canExecute = true;
        vm.ExecuteCommand.CanExecute.Subscribe(x => canExecute = x);

        vm.Accounts.SelectNoneCommand.Execute().Subscribe(_ => { });

        canExecute.Should().BeFalse();
    }
}

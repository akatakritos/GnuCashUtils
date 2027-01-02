using System.Reactive.Concurrency;
using System.Reactive.Linq;
using AwesomeAssertions;
using GnuCashUtils.Reporting.CashFlowReport;
using GnuCashUtils.Reporting.Shared;
using GnuCashUtils.Tests.Reporting.Shared;
using MediatR;
using NSubstitute;
using ReactiveUI;

namespace GnuCashUtils.Tests.Reporting.CashFlowReport;

public class CashFlowReportViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public static readonly ReportAccount Salary = new("s", "Salary", "Income:Salary", "INCOME");
        public static readonly ReportAccount Rent = new("rent", "Rent", "Expenses:Rent", "EXPENSE");
        public static readonly ReportAccount Checking = new("c", "Checking", "Assets:Checking", "BANK");

        public IMediator MockMediator = Substitute.For<IMediator>();
        public List<ReportAccount> Accounts = [Salary, Rent, Checking];
        public ExecuteCashFlowReport? Sent;
        public FetchReportAccounts? Fetched;

        public CashFlowReportViewModel BuildSubject()
        {
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
            MockMediator.Send(Arg.Any<FetchReportAccounts>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Fetched = call.Arg<FetchReportAccounts>();
                    return Task.FromResult(Accounts);
                });
            MockMediator.Send(Arg.Any<ExecuteCashFlowReport>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Sent = call.Arg<ExecuteCashFlowReport>();
                    return Task.FromResult<CashFlowData>(null!);
                });

            var vm = new CashFlowReportViewModel(MockMediator, new TestClock(new DateTime(2026, 12, 24)));
            vm.Activator.Activate();
            return vm;
        }
    }

    [Fact]
    public void LoadsIncomeExpenseAssetAndLiabilityAccountsAndSelectsAllOfThem()
    {
        var vm = _fixture.BuildSubject();

        _fixture.Fetched!.AccountTypes.Should().Contain(["INCOME", "EXPENSE", "BANK", "STOCK", "CREDIT"]);
        vm.Accounts.SelectedAccounts.Should().BeEquivalentTo(_fixture.Accounts);
    }

    [Fact]
    public async Task RunningSendsTheChosenDatesAndAccounts()
    {
        var vm = _fixture.BuildSubject();
        vm.Range.ThisYearCommand.Execute().Subscribe(_ => { });
        vm.Accounts.Items.Single(i => i.Account == Fixture.Checking).IsSelected = false;

        await vm.ExecuteCommand.Execute();

        var sent = _fixture.Sent!;
        sent.From.Should().Be(new DateOnly(2026, 1, 1));
        sent.To.Should().Be(new DateOnly(2026, 12, 24));
        sent.AccountGuids.Should().Equal("s", "rent");
        sent.GroupByCategory.Should().BeTrue();
        sent.CardsPaidInFull.Should().BeTrue();
    }

    [Fact]
    public async Task CardsCanBeShownAsDebt()
    {
        var vm = _fixture.BuildSubject();
        vm.CardsPaidInFull = false;

        await vm.ExecuteCommand.Execute();

        _fixture.Sent!.CardsPaidInFull.Should().BeFalse();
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
}

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.BulkEdit;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Controls;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.BulkEdit;

public class BulkEditScreenTests(ITestOutputHelper output)
{
    private static readonly Account Checking = new() { Guid = "checking", Name = "Checking", FullName = "Assets:Checking" };
    private static readonly Account Savings = new() { Guid = "savings", Name = "Savings", FullName = "Assets:Savings" };

    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IAccountStore _accountStore = Substitute.For<IAccountStore>();

    private static List<TransactionViewModel> Transactions() =>
    [
        new() { TransactionGuid = "t1", SplitGuid = "s1", Description = "Coffee Shop", Amount = -5m, Date = new(2024, 1, 10) },
        new() { TransactionGuid = "t2", SplitGuid = "s2", Description = "Gas Station", Amount = -60m, Date = new(2024, 1, 15) },
        new() { TransactionGuid = "t3", SplitGuid = "s3", Description = "Grocery Store", Amount = -120m, Date = new(2024, 1, 20) },
    ];

    private (Window Window, BulkEditScreen Screen, BulkEditScreenViewModel Vm) BuildScreen()
    {
        var accounts = new SourceCache<Account, string>(a => a.Guid);
        accounts.AddOrUpdate([Savings, Checking]);
        _accountStore.Accounts.Returns(accounts);
        _mediator.Send(Arg.Any<FetchTransactions>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Transactions()));
        _mediator.Send(Arg.Any<MoveTransactionsCommand>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var vm = new BulkEditScreenViewModel(_mediator, store: _accountStore);
        var screen = new BulkEditScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 2);
        return (window, screen, vm);
    }

    private void Screenshot(Window window, string name) =>
        output.WriteLine($"Screenshot: {window.SaveScreenshot(name)}");

    [AvaloniaFact]
    public void AccountPickersListAccountsSortedByName()
    {
        var (_, screen, _) = BuildScreen();

        var pickers = screen.GetLogicalDescendants().OfType<AccountComboBox>().ToList();
        pickers.Should().HaveCount(2);
        pickers.Should().AllSatisfy(p =>
            p.ItemsSource!.Cast<Account>().Select(a => a.FullName).Should().Equal("Assets:Checking", "Assets:Savings"));
    }

    [AvaloniaFact]
    public void ChoosingASourceAccountLoadsItsTransactions()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("TransactionsGrid");

        vm.SourceAccount = Checking;
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);
        Screenshot(window, "bulkedit-1-loaded");

        vm.SearchText = "gas";
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 1);
        grid.VisibleRows().Single().CellTexts().Should().Contain("Gas Station");
    }

    [AvaloniaFact]
    public void MoveIsEnabledBySelectionAndMovesTheSelectedTransactions()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("TransactionsGrid");
        var move = screen.Find<Button>("MoveButton");

        vm.SourceAccount = Checking;
        vm.DestinationAccount = Savings;
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);
        move.IsEffectivelyEnabled.Should().BeFalse("nothing is selected yet");

        var selected = vm.Transactions.Where(t => t.TransactionGuid is "t1" or "t3").ToList();
        foreach (var t in selected) grid.SelectedItems.Add(t);
        UiTestHelpers.PumpUntil(() => move.IsEffectivelyEnabled);
        Screenshot(window, "bulkedit-2-selected");

        move.Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => _mediator.ReceivedCalls().Any(c => c.GetArguments()[0] is MoveTransactionsCommand));

        var sent = (MoveTransactionsCommand)_mediator.ReceivedCalls()
            .Select(c => c.GetArguments()[0]).Single(a => a is MoveTransactionsCommand)!;
        sent.SourceGuid.Should().Be("checking");
        sent.DestinationGuid.Should().Be("savings");
        sent.Transactions.Should().NotBeNull("the view should pass the grid's selected rows to the move");
        sent.Transactions.Select(t => t.TransactionGuid).Should().BeEquivalentTo("t1", "t3");
    }
}

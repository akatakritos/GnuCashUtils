using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Input;
using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Tagger;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.Tagger;

public class TaggerScreenTests(ITestOutputHelper output)
{
    private static readonly Account Checking = new() { Guid = "checking", Name = "Checking", FullName = "Assets:Checking" };
    private static readonly Tag Food = new("food");
    private static readonly Tag Transport = new("transport");

    private readonly IMediator _mediator = Substitute.For<IMediator>();

    private static List<TaggedTransaction> Transactions()
    {
        var coffee = new TaggedTransaction
        {
            TransactionGuid = "t1", Description = "Coffee Shop", Amount = -5m, Date = new(2024, 1, 10), Account = Checking
        };
        coffee.Tags.Add(Food);
        coffee.IsDirty = false;
        return
        [
            coffee,
            new() { TransactionGuid = "t2", Description = "Gas Station", Amount = -60m, Date = new(2024, 1, 15), Account = Checking },
            new() { TransactionGuid = "t3", Description = "Grocery Store", Amount = -120m, Date = new(2024, 1, 20), Account = Checking },
        ];
    }

    private (Window Window, TaggerScreen Screen, TaggerScreenViewModel Vm) BuildScreen()
    {
        _mediator.Send(Arg.Any<SearchTransactions>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Transactions()));
        _mediator.Send(Arg.Any<FetchTags>()).Returns(_ => Task.FromResult(new HashSet<Tag> { Transport, Food }));
        _mediator.Send(Arg.Any<ApplyTags>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var vm = new TaggerScreenViewModel(_mediator);
        var screen = new TaggerScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        var grid = screen.Find<DataGrid>("TransactionsGrid");
        // Search is throttled 250ms on the task pool; tags are fetched when the view activates
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3 && vm.Tags.Count == 2);
        return (window, screen, vm);
    }

    private void Screenshot(Window window, string name) =>
        output.WriteLine($"Screenshot: {window.SaveScreenshot(name)}");

    private static Button ButtonFor(Control root, System.Windows.Input.ICommand command) =>
        root.GetLogicalDescendants().OfType<Button>().Single(b => b.Command == command);

    [AvaloniaFact]
    public void ActivationLoadsTransactionsAndTagSuggestions()
    {
        var (window, screen, _) = BuildScreen();
        Screenshot(window, "tagger-1-loaded");

        var tagBox = screen.Find<AutoCompleteBox>("TagBox");
        tagBox.ItemsSource!.Cast<Tag>().Should().Equal(Food, Transport);
        tagBox.PlaceholderText.Should().Be("Tag name or name=value…");
    }

    [AvaloniaFact]
    public void TaggingSelectedRowsAndSavingSendsTheDirtyTransactions()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("TransactionsGrid");

        // Grid selection is synced to the VM by code-behind; the existing "food" tag becomes a pending op
        var rows = vm.Transactions.Where(t => t.TransactionGuid is "t1" or "t2").ToList();
        foreach (var t in rows) grid.SelectedItems.Add(t);
        UiTestHelpers.Pump();
        vm.SelectedTransactions.Should().BeEquivalentTo(rows);
        vm.PendingOperations.Should().ContainSingle(o => o.Tag == Food && o.Operation == OperationType.None);

        // Type a new tag and press Enter (the TagBox KeyDown handler in code-behind)
        var tagBox = screen.Find<AutoCompleteBox>("TagBox");
        tagBox.Focus();
        tagBox.Text = "vacation=disney";
        UiTestHelpers.Pump();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        UiTestHelpers.Pump();

        var vacation = new Tag("vacation", "disney");
        vm.PendingOperations.Should().ContainSingle(o => o.Tag == vacation && o.Operation == OperationType.Add);
        tagBox.Text.Should().BeEmpty();
        Screenshot(window, "tagger-2-pending");

        ButtonFor(screen, vm.ApplyCommand).Command!.Execute(null);
        UiTestHelpers.Pump();
        rows.Should().AllSatisfy(t =>
        {
            t.Tags.Should().Contain(vacation);
            t.IsDirty.Should().BeTrue();
        });

        ButtonFor(screen, vm.SaveCommand).Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => rows.All(t => !t.IsDirty));
        _mediator.Received(1).Send(
            Arg.Is<ApplyTags>(a => a.Transactions.Select(t => t.TransactionGuid).Order().SequenceEqual(new[] { "t1", "t2" })),
            Arg.Any<CancellationToken>());
    }
}

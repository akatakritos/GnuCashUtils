using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AwesomeAssertions;
using GnuCashUtils.Reporting;
using GnuCashUtils.Reporting.CashFlowReport;
using GnuCashUtils.Reporting.ExpensesReport;
using GnuCashUtils.Reporting.Shared;
using MediatR;
using NSubstitute;
using ReactiveUI.Avalonia.Reactive;

namespace GnuCashUtils.UiTests.Reporting;

public class ExpensesAndCashFlowViewTests(ITestOutputHelper output)
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private static readonly TimeProvider Clock = new FixedTime(new DateTime(2026, 12, 24));

    private class FixedTime(DateTime local) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(local, TimeSpan.Zero);
    }

    private static List<ReportAccount> Accounts(params string[] fullNames) =>
        fullNames.Select((n, i) => new ReportAccount($"a{i}", n.Split(':')[^1], n, n.Split(':')[0] == "Expenses" ? "EXPENSE" : "BANK")).ToList();

    private static readonly string[] ExpenseNames =
    [
        "Expenses:Food:Groceries", "Expenses:Food:Restaurants", "Expenses:Housing:Rent", "Expenses:Housing:Utilities",
        "Expenses:Transportation:Gas", "Expenses:Transportation:Insurance", "Expenses:Health:Doctor", "Expenses:Entertainment",
        "Expenses:Travel", "Expenses:Gifts", "Expenses:Clothing", "Expenses:Pets",
    ];

    private (Window Window, ReportingScreen Screen, TView View) Show<TVm, TView>(TVm report) where TVm : class, IReport where TView : Control
    {
        var screen = new ReportingScreen { ViewModel = new ReportingScreenViewModel([report]) };
        var window = UiTestHelpers.ShowInWindow(screen);

        screen.GetLogicalDescendants().OfType<ComboBox>().First().SelectedItem = report;
        var host = screen.GetVisualDescendants().OfType<ViewModelViewHost>().Single();
        UiTestHelpers.PumpUntil(() => host.Content is TView);
        return (window, screen, (TView)host.Content!);
    }

    private (Window, ReportingScreen, ExpensesReportView, ExpensesReportViewModel) ShowExpenses(params string[] accounts)
    {
        _mediator.Send(Arg.Any<FetchReportAccounts>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Accounts(accounts.Length > 0 ? accounts : ExpenseNames)));
        var vm = new ExpensesReportViewModel(_mediator, Clock);
        var (window, screen, view) = Show<ExpensesReportViewModel, ExpensesReportView>(vm);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Items.Count > 0);
        return (window, screen, view, vm);
    }

    private static Button RunButton(Control screen) =>
        screen.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Run Report");

    private static IEnumerable<CheckBox> AccountBoxes(Control view) =>
        view.Find<ItemsControl>("AccountList").GetVisualDescendants().OfType<CheckBox>();

    [AvaloniaFact]
    public void ExpensesShowsEveryExpenseAccountTickedAndLastMonthSelected()
    {
        var (window, _, view, _) = ShowExpenses();

        AccountBoxes(view).Should().HaveCount(ExpenseNames.Length);
        AccountBoxes(view).Should().OnlyContain(c => c.IsChecked == true);
        view.Find<TextBlock>("SummaryText").Text.Should().Be("12 of 12 selected");
        view.Find<CalendarDatePicker>("FromPicker").SelectedDate.Should().Be(new DateTime(2026, 11, 1));
        view.Find<CalendarDatePicker>("ToPicker").SelectedDate.Should().Be(new DateTime(2026, 11, 30));
        view.Find<ComboBox>("CompareBox").SelectedItem.Should().BeOfType<CompareOption>()
            .Which.Mode.Should().Be(CompareMode.PreviousPeriod);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("expenses-report-1-default")}");
    }

    [AvaloniaFact]
    public void UntickingAnAccountUpdatesTheSummary()
    {
        var (window, _, view, vm) = ShowExpenses();

        AccountBoxes(view).First().IsChecked = false;
        UiTestHelpers.Pump();

        view.Find<TextBlock>("SummaryText").Text.Should().Be("11 of 12 selected");
        vm.Accounts.SelectedCount.Should().Be(11);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("expenses-report-2-one-unticked")}");
    }

    [AvaloniaFact]
    public void NoneDisablesRunAndShowsAMessageAndAllBringsItBack()
    {
        var (window, screen, view, _) = ShowExpenses();
        RunButton(screen).IsEffectivelyEnabled.Should().BeTrue();

        view.Find<Button>("SelectNoneButton").Command!.Execute(null);
        UiTestHelpers.Pump();

        RunButton(screen).IsEffectivelyEnabled.Should().BeFalse();
        view.Find<TextBlock>("RangeError").IsVisible.Should().BeTrue();
        AccountBoxes(view).Should().OnlyContain(c => c.IsChecked == false);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("expenses-report-3-none")}");

        view.Find<Button>("SelectAllButton").Command!.Execute(null);
        UiTestHelpers.Pump();

        RunButton(screen).IsEffectivelyEnabled.Should().BeTrue();
        view.Find<TextBlock>("RangeError").IsVisible.Should().BeFalse();
    }

    [AvaloniaFact]
    public void TypingInTheFilterNarrowsTheList()
    {
        var (window, _, view, _) = ShowExpenses();

        view.Find<TextBox>("FilterBox").Text = "food";
        UiTestHelpers.Pump();

        AccountBoxes(view).Select(c => c.Content).Should().BeEquivalentTo(["Expenses:Food:Groceries", "Expenses:Food:Restaurants"]);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("expenses-report-4-filtered")}");
    }

    [AvaloniaFact]
    public void PresetButtonsFillInTheDates()
    {
        var (_, _, view, _) = ShowExpenses();

        view.Find<Button>("LastYearButton").Command!.Execute(null);
        UiTestHelpers.Pump();

        view.Find<CalendarDatePicker>("FromPicker").SelectedDate.Should().Be(new DateTime(2025, 1, 1));
        view.Find<CalendarDatePicker>("ToPicker").SelectedDate.Should().Be(new DateTime(2025, 12, 31));
    }

    [AvaloniaFact]
    public void RunReportSendsTheTickedAccountsAndDates()
    {
        var (_, screen, view, _) = ShowExpenses();
        _mediator.Send(Arg.Any<ExecuteExpensesReport>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ExpensesReportData>(null!));
        AccountBoxes(view).First().IsChecked = false;
        UiTestHelpers.Pump();

        RunButton(screen).Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => _mediator.ReceivedCalls().Any(c => c.GetArguments()[0] is ExecuteExpensesReport));

        _mediator.Received(1).Send(
            Arg.Is<ExecuteExpensesReport>(r => r.AccountGuids.Count == 11 && !r.AccountGuids.Contains("a0")
                                               && r.From == new DateOnly(2026, 11, 1) && r.To == new DateOnly(2026, 11, 30)),
            Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public void CashFlowShowsEveryAccountTicked()
    {
        _mediator.Send(Arg.Any<FetchReportAccounts>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Accounts(["Income:Salary", "Expenses:Food", "Expenses:Rent", "Assets:Checking", "Assets:Brokerage", "Liabilities:Mortgage"])));
        var vm = new CashFlowReportViewModel(_mediator, Clock);
        var (window, _, view) = Show<CashFlowReportViewModel, CashFlowReportView>(vm);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Items.Count > 0);

        AccountBoxes(view).Should().HaveCount(6).And.OnlyContain(c => c.IsChecked == true);
        view.Find<CheckBox>("GroupBox").IsChecked.Should().BeTrue();
        view.Find<CheckBox>("CardsBox").IsChecked.Should().BeTrue();
        output.WriteLine($"Screenshot: {window.SaveScreenshot("cash-flow-report-1-default")}");
    }
}

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AwesomeAssertions;
using ReactiveUI.Avalonia.Reactive;
using GnuCashUtils.Core;
using GnuCashUtils.Reporting;
using GnuCashUtils.Reporting.TransactionReport;
using GnuCashUtils.Tagger;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.Reporting;

public class ReportingScreenTests(ITestOutputHelper output)
{
    private static readonly Tag Vacation = new("vacation", "disney-2024");
    private static readonly Tag Food = new("food");

    private readonly IMediator _mediator = Substitute.For<IMediator>();

    private (Window Window, ReportingScreen Screen, ReportingScreenViewModel Vm, TransactionReportViewModel Report) BuildScreen()
    {
        _mediator.Send(Arg.Any<FetchTags>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new HashSet<Tag> { Vacation, Food }));
        _mediator.Send(Arg.Any<ExecuteTransactionReport>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var report = new TransactionReportViewModel(_mediator);
        var vm = new ReportingScreenViewModel([report]);
        var screen = new ReportingScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        return (window, screen, vm, report);
    }

    private static ViewModelViewHost Host(Control screen) =>
        screen.GetVisualDescendants().OfType<ViewModelViewHost>().Single();

    [AvaloniaFact]
    public void ShowsPlaceholderUntilAReportIsSelected()
    {
        var (window, screen, _, _) = BuildScreen();

        screen.GetLogicalDescendants().OfType<TextBlock>()
            .Single(t => t.Text == "No report selected").IsVisible.Should().BeTrue();
        Host(screen).IsVisible.Should().BeFalse();
        RunButton(screen).IsEffectivelyEnabled.Should().BeFalse();
        output.WriteLine($"Screenshot: {window.SaveScreenshot("reporting-1-empty")}");
    }

    [AvaloniaFact]
    public void SelectingAReportHostsItsViewAndRunsItForTheChosenTag()
    {
        var (window, screen, _, report) = BuildScreen();

        // Pick the report through the ComboBox, as a user would
        var reportPicker = screen.GetLogicalDescendants().OfType<ComboBox>().First();
        reportPicker.SelectedItem = report;

        // ViewModelViewHost resolves TransactionReport via ReactiveUI.Binding's generated view lookup,
        // and the hosted view's activation loads the tags
        UiTestHelpers.PumpUntil(() => Host(screen).Content is TransactionReport && report.Tags.Count == 2);
        var reportView = (TransactionReport)Host(screen).Content!;
        report.Tags.Should().Equal(Food, Vacation);

        // CanExecute flows from the selected report's command through Observable.Switch
        RunButton(screen).IsEffectivelyEnabled.Should().BeFalse("no tag is selected yet");
        reportView.GetLogicalDescendants().OfType<ComboBox>().Single().SelectedItem = Vacation;
        UiTestHelpers.PumpUntil(() => RunButton(screen).IsEffectivelyEnabled);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("reporting-2-selected")}");

        RunButton(screen).Command!.Execute(null);
        UiTestHelpers.PumpUntil(() => _mediator.ReceivedCalls().Any(c => c.GetArguments()[0] is ExecuteTransactionReport));
        _mediator.Received(1).Send(Arg.Is<ExecuteTransactionReport>(r => r.Tag == Vacation), Arg.Any<CancellationToken>());
    }

    private static Button RunButton(Control screen) =>
        screen.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == "Run Report");
}

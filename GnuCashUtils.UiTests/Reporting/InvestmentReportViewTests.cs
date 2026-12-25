using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AwesomeAssertions;
using GnuCashUtils.Reporting;
using GnuCashUtils.Reporting.InvestmentReport;
using MediatR;
using NSubstitute;
using ReactiveUI.Avalonia.Reactive;

namespace GnuCashUtils.UiTests.Reporting;

public class InvestmentReportViewTests(ITestOutputHelper output)
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();

    private (Window Window, ReportingScreen Screen, InvestmentReportViewModel Report, InvestmentReportView View) BuildScreen()
    {
        var report = new InvestmentReportViewModel(_mediator, new FixedTime(new DateTime(2026, 12, 24)));
        var screen = new ReportingScreen { ViewModel = new ReportingScreenViewModel([report]) };
        var window = UiTestHelpers.ShowInWindow(screen);

        screen.GetLogicalDescendants().OfType<ComboBox>().First().SelectedItem = report;
        var host = screen.GetVisualDescendants().OfType<ViewModelViewHost>().Single();
        UiTestHelpers.PumpUntil(() => host.Content is InvestmentReportView);
        return (window, screen, report, (InvestmentReportView)host.Content!);
    }

    private class FixedTime(DateTime local) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(local, TimeSpan.Zero);
    }

    private static Button RunButton(Control screen) =>
        screen.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Run Report");

    [AvaloniaFact]
    public void ShowsTheDatePickersAndDefaultsToAllTimeThroughToday()
    {
        var (window, _, _, view) = BuildScreen();

        view.Find<CalendarDatePicker>("FromPicker").SelectedDate.Should().BeNull();
        view.Find<CalendarDatePicker>("ToPicker").SelectedDate.Should().Be(new DateTime(2026, 12, 24));
        output.WriteLine($"Screenshot: {window.SaveScreenshot("investment-report-1-default")}");
    }

    [AvaloniaFact]
    public void PresetButtonsFillInTheDates()
    {
        var (window, _, _, view) = BuildScreen();

        view.Find<Button>("LastYearButton").Command!.Execute(null);
        UiTestHelpers.Pump();

        view.Find<CalendarDatePicker>("FromPicker").SelectedDate.Should().Be(new DateTime(2025, 1, 1));
        view.Find<CalendarDatePicker>("ToPicker").SelectedDate.Should().Be(new DateTime(2025, 12, 31));
        output.WriteLine($"Screenshot: {window.SaveScreenshot("investment-report-2-last-year")}");
    }

    [AvaloniaFact]
    public void BackwardsRangeDisablesRunAndShowsAMessage()
    {
        var (window, screen, report, view) = BuildScreen();
        RunButton(screen).IsEffectivelyEnabled.Should().BeTrue();

        report.From = new DateTime(2026, 6, 1);
        report.To = new DateTime(2026, 1, 1);
        UiTestHelpers.Pump();

        RunButton(screen).IsEffectivelyEnabled.Should().BeFalse();
        view.GetLogicalDescendants().OfType<TextBlock>()
            .Single(t => t.Text!.StartsWith("The start date")).IsVisible.Should().BeTrue();
        output.WriteLine($"Screenshot: {window.SaveScreenshot("investment-report-3-backwards")}");
    }
}

using System.Reactive.Concurrency;
using System.Reactive.Linq;
using AwesomeAssertions;
using GnuCashUtils.Reporting.InvestmentReport;
using MediatR;
using NSubstitute;
using ReactiveUI;

namespace GnuCashUtils.Tests.Reporting.InvestmentReport;

public class InvestmentReportViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public IMediator MockMediator = Substitute.For<IMediator>();
        public DateTime Today = new(2026, 12, 24);
        public ExecuteInvestmentReport? Sent;

        public InvestmentReportViewModel BuildSubject()
        {
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
            MockMediator.Send(Arg.Any<ExecuteInvestmentReport>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Sent = call.Arg<ExecuteInvestmentReport>();
                    return Task.FromResult<InvestmentReportData>(null!);
                });
            return new InvestmentReportViewModel(MockMediator, new FixedTime(Today));
        }
    }

    private class FixedTime(DateTime local) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(local, TimeSpan.Zero);
    }

    [Fact]
    public void DefaultsToAllTimeThroughToday()
    {
        var vm = _fixture.BuildSubject();

        vm.From.Should().BeNull();
        vm.To.Should().Be(new DateTime(2026, 12, 24));
    }

    [Fact]
    public void ThisYearPresetRunsFromJanuaryFirstToToday()
    {
        var vm = _fixture.BuildSubject();

        vm.ThisYearCommand.Execute().Subscribe(_ => { });

        vm.From.Should().Be(new DateTime(2026, 1, 1));
        vm.To.Should().Be(new DateTime(2026, 12, 24));
    }

    [Fact]
    public void LastYearPresetCoversTheWholeOfLastYear()
    {
        var vm = _fixture.BuildSubject();

        vm.LastYearCommand.Execute().Subscribe(_ => { });

        vm.From.Should().Be(new DateTime(2025, 1, 1));
        vm.To.Should().Be(new DateTime(2025, 12, 31));
    }

    [Fact]
    public void AllTimePresetClearsTheStartDate()
    {
        var vm = _fixture.BuildSubject();
        vm.LastYearCommand.Execute().Subscribe(_ => { });

        vm.AllTimeCommand.Execute().Subscribe(_ => { });

        vm.From.Should().BeNull();
        vm.To.Should().Be(new DateTime(2026, 12, 24));
    }

    [Fact]
    public void CannotRunWhenTheStartIsAfterTheEnd()
    {
        var vm = _fixture.BuildSubject();
        var canExecute = true;
        vm.ExecuteCommand.CanExecute.Subscribe(x => canExecute = x);

        vm.From = new DateTime(2026, 6, 1);
        vm.To = new DateTime(2026, 1, 1);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public async Task RunningSendsTheChosenDates()
    {
        var vm = _fixture.BuildSubject();
        vm.LastYearCommand.Execute().Subscribe(_ => { });

        await vm.ExecuteCommand.Execute();

        _fixture.Sent.Should().NotBeNull();
        _fixture.Sent!.From.Should().Be(new DateOnly(2025, 1, 1));
        _fixture.Sent.To.Should().Be(new DateOnly(2025, 12, 31));
    }
}

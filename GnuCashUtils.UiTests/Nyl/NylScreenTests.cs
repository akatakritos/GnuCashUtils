using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Core;
using GnuCashUtils.Nyl;
using MediatR;
using NSubstitute;

namespace GnuCashUtils.UiTests.Nyl;

public class NylScreenTests(ITestOutputHelper output)
{
    private static readonly Account Root = new() { Guid = "root", Name = "Retirement", FullName = "Assets:Retirement" };
    private static readonly Account Sep = new() { Guid = "sep", Name = "SEP", FullName = "Assets:Retirement:SEP", Code = "57001111", Parent = Root };
    private static readonly Account Fund = new() { Guid = "moeax", Name = "M-NYLI Growth Etf Allocation Fund A", FullName = "Assets:Retirement:SEP:M-NYLI Growth Etf Allocation Fund A", Parent = Sep };
    private static readonly Account Dividends = new() { Guid = "div", Name = "IRA Dividends", FullName = "Income:IRA Dividends" };

    [AvaloniaFact]
    public void ItShowsResolvedAndUnresolvedRows()
    {
        Sep.Children.Clear();
        Sep.Children.Add(Fund);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ParseNylCsvRequest>(), Arg.Any<CancellationToken>()).Returns(new NylParseResult(
        [
            new(2, new DateOnly(2026, 12, 30), "Growth", "MOEAX", "1111", "INCOME REINVEST", 0.24404m, 40.831m, 16.08m, 656.57m),
            new(3, new DateOnly(2026, 12, 30), "Growth", "MOEAX", "1111", "MYSTERY TYPE", null, 98.152m, 17.32m, 1700m),
        ], []));
        mediator.Send(Arg.Any<FetchFundAccounts>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["moeax"] = "MOEAX" });

        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig
        {
            Nyl = new NylConfig
            {
                Parent = Root.FullName,
                Accounts = { ["SEP"] = new() { Dividends = Dividends.FullName, Purchases = Dividends.FullName, LongTermCapGains = Dividends.FullName, ShortTermCapGains = Dividends.FullName } }
            }
        });
        var accounts = new SourceCache<Account, string>(a => a.Guid);
        accounts.AddOrUpdate([Root, Sep, Fund, Dividends]);
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(accounts);

        var vm = new NylScreenViewModel(mediator, config, store);
        var screen = new NylScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 4);

        _ = vm.LoadCsv("/tmp/history.csv");
        UiTestHelpers.PumpUntil(() => vm.Rows.Count == 2);
        UiTestHelpers.PumpUntil(() => screen.Find<DataGrid>("NylDataGrid").VisibleRows().Count() == 2);

        vm.Rows[0].IsValid.Should().BeTrue();
        vm.Rows[1].IsValid.Should().BeFalse();
        vm.InvalidCount.Should().Be(1);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("nyl-screen")}");

        // Typing in an account cell highlights the best match and Tab accepts it
        var grid = screen.Find<DataGrid>("NylDataGrid");
        vm.Rows[1].OffsetAccount.Should().BeNull();
        grid.Focus();
        grid.SelectedItem = vm.Rows[1];
        grid.CurrentColumn = grid.Columns.Single(c => (string?)c.Header == "Offset Account");
        grid.BeginEdit().Should().BeTrue();
        UiTestHelpers.Pump();
        window.KeyTextInput("divid");
        UiTestHelpers.Pump();
        vm.Rows[1].OffsetAccount.Should().BeNull("nothing is accepted yet");
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        UiTestHelpers.Pump();
        vm.Rows[1].OffsetAccount.Should().Be(Dividends);
    }

    [AvaloniaFact]
    public void ItEnablesSaveWhenEveryRowResolvedOnItsOwn()
    {
        Sep.Children.Clear();
        Sep.Children.Add(Fund);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ParseNylCsvRequest>(), Arg.Any<CancellationToken>()).Returns(new NylParseResult(
        [
            new(2, new DateOnly(2026, 12, 30), "Growth", "MOEAX", "1111", "INCOME REINVEST", 0.24404m, 40.831m, 16.08m, 656.57m),
        ], []));
        mediator.Send(Arg.Any<FetchFundAccounts>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["moeax"] = "MOEAX" });

        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig
        {
            Nyl = new NylConfig
            {
                Parent = Root.FullName,
                Accounts = { ["SEP"] = new() { Dividends = Dividends.FullName, Purchases = Dividends.FullName, LongTermCapGains = Dividends.FullName, ShortTermCapGains = Dividends.FullName } }
            }
        });
        var accounts = new SourceCache<Account, string>(a => a.Guid);
        accounts.AddOrUpdate([Root, Sep, Fund, Dividends]);
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(accounts);

        var vm = new NylScreenViewModel(mediator, config, store);
        var screen = new NylScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 4);

        _ = vm.LoadCsv("/tmp/history.csv");
        UiTestHelpers.PumpUntil(() => vm.Rows.Count == 1);
        UiTestHelpers.PumpUntil(() => screen.Find<DataGrid>("NylDataGrid").VisibleRows().Count() == 1);

        vm.Rows[0].IsValid.Should().BeTrue();
        var canSave = false;
        using var subscription = vm.SaveCommand.CanExecute.Subscribe(c => canSave = c);
        UiTestHelpers.PumpUntil(() => canSave);
        canSave.Should().BeTrue();
    }
}

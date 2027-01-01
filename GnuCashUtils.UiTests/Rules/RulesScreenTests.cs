using System.Reactive.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;
using ReactiveUI;

namespace GnuCashUtils.UiTests.Rules;

public class RulesScreenTests(ITestOutputHelper output)
{
    private (Window Window, RulesScreen Screen, RulesScreenViewModel Vm) BuildScreen()
    {
        var rulesService = Substitute.For<IRulesService>();
        var loaded = new LoadedRules(
        [
            new Rule { Name = "gas snack", Description = "QT|casey", MaxAmount = 10, Account = "Expenses:Dining:Quick Service" },
            new Rule { Name = "QuikTrip gas", Description = "QT|casey", Bank = "Discover", Account = "Expenses:Auto:Gas", NewDescription = "QuikTrip" },
            new Rule { Name = "big Amazon", Description = "^AMAZON", MinAmount = 100, Account = "Expenses:Shopping" },
        ], []);
        rulesService.Reload().Returns(loaded);
        rulesService.CurrentRules.Returns(loaded);

        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig { Banks = [new BankConfig { Name = "Discover" }, new BankConfig { Name = "Checking" }] });

        var accounts = new SourceCache<Account, string>(a => a.FullName);
        accounts.AddOrUpdate(
        [
            new Account { Guid = "1", Name = "Quick Service", FullName = "Expenses:Dining:Quick Service" },
            new Account { Guid = "2", Name = "Gas", FullName = "Expenses:Auto:Gas" },
            new Account { Guid = "3", Name = "Shopping", FullName = "Expenses:Shopping" },
        ]);
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(accounts);
        store.AccountTree.Returns(accounts);

        var vm = new RulesScreenViewModel(Substitute.For<IMediator>(), rulesService, config, store, Substitute.For<IToastService>());
        var screen = new RulesScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        UiTestHelpers.PumpUntil(() => vm.Accounts.Count == 3);
        return (window, screen, vm);
    }

    [AvaloniaFact]
    public void TheReadOnlyTableDescribesEachRuleInWords()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("RulesGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);

        output.WriteLine($"Screenshot: {window.SaveScreenshot("rules-1-split-editor")}");

        grid.IsReadOnly.Should().BeTrue();
        var rows = grid.VisibleRows().Select(r => string.Join(" | ", r.CellTexts().Where(t => t != ""))).ToList();
        rows[0].Should().Contain("gas snack").And.Contain("when description matches QT|casey and amount ≤ 10 then set account to Expenses:Dining:Quick Service");
        rows[2].Should().Contain("amount ≥ 100");
        screen.Find<Button>("SaveButton").Command!.CanExecute(null).Should().BeFalse("nothing has changed");
    }

    [AvaloniaFact]
    public void SelectingARuleShowsItInTheFormAndEditingUpdatesTheTable()
    {
        var (window, screen, vm) = BuildScreen();
        var grid = screen.Find<DataGrid>("RulesGrid");
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Count() == 3);

        vm.SelectedRule = vm.Rules[1];
        UiTestHelpers.PumpUntil(() => screen.Find<TextBox>("NameBox").Text == "QuikTrip gas");
        screen.Find<TextBox>("DescriptionBox").Text.Should().Be("QT|casey");
        screen.Find<AutoCompleteBox>("AccountBox").Text.Should().Be("Expenses:Auto:Gas");
        screen.Find<TextBox>("NewDescriptionBox").Text.Should().Be("QuikTrip");

        screen.Find<TextBox>("MaxBox").Text = "25";
        UiTestHelpers.PumpUntil(() => grid.VisibleRows().Any(r => r.CellTexts().Any(t => t.Contains("amount ≤ 25"))));
        output.WriteLine($"Screenshot: {window.SaveScreenshot("rules-2-edit-selected")}");

        vm.IsDirty.Should().BeTrue();
    }

    [AvaloniaFact]
    public void AProblemShowsOnTheRowAndInTheForm()
    {
        var (window, screen, vm) = BuildScreen();
        UiTestHelpers.PumpUntil(() => screen.Find<DataGrid>("RulesGrid").VisibleRows().Any());

        vm.Rules[0].Description = "QT(";
        UiTestHelpers.PumpUntil(() => screen.Find<TextBlock>("SelectedProblemsText").Text?.Contains("not a valid regex") == true);

        output.WriteLine($"Screenshot: {window.SaveScreenshot("rules-3-problem")}");
        screen.Find<Button>("SaveButton").Command!.CanExecute(null).Should().BeFalse();
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Tab, "Expenses:Shopping")]
    [InlineData(PhysicalKey.Escape, "shop")]
    public void TabAcceptsTheHighlightedAccountAndEscapeKeepsTheTypedText(PhysicalKey key, string expected)
    {
        var (window, screen, vm) = BuildScreen();
        vm.SelectedRule = vm.Rules[1];
        var box = screen.Find<AutoCompleteBox>("AccountBox");
        UiTestHelpers.PumpUntil(() => box.Text == "Expenses:Auto:Gas");

        box.Focus(); // selects the existing text, so typing replaces it
        UiTestHelpers.Pump();
        window.KeyTextInput("shop");
        UiTestHelpers.PumpUntil(() => box.IsDropDownOpen);
        vm.Rules[1].Account.Should().Be("shop");

        window.KeyPressQwerty(key, RawInputModifiers.None);
        UiTestHelpers.Pump();
        box.IsDropDownOpen.Should().BeFalse();
        vm.Rules[1].Account.Should().Be(expected);
    }
}

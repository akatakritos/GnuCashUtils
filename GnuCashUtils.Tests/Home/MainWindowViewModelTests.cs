using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Home;
using GnuCashUtils.Rules;
using NSubstitute;

namespace GnuCashUtils.Tests.Home;

public class MainWindowViewModelTests
{
    private static MainWindowViewModel Build(IRuleDraftService drafts)
    {
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig { Database = "/tmp/test.gnucash" });
        var store = Substitute.For<IAccountStore>();
        store.Load().Returns(Task.CompletedTask);
        return new MainWindowViewModel(Substitute.For<IDbConnectionFactory>(), config, store, ruleDrafts: drafts);
    }

    [Fact]
    public void TheRulesEditorIsInTheSidebar()
    {
        var vm = Build(new RuleDraftService());

        vm.NavItems.Should().ContainSingle(n => n.Key == "rules" && n.ScreenVmType == typeof(RulesScreenViewModel));
    }

    [Fact]
    public void RequestingARuleDraftShowsTheRulesEditor()
    {
        var drafts = new RuleDraftService();
        var vm = Build(drafts);
        vm.SelectedNavItem = vm.NavItems.First(n => n.Key == "categorization");

        drafts.Request(new RuleDraft("QT", "Expenses:Gas"));

        vm.SelectedNavItem!.Key.Should().Be("rules");
    }
}

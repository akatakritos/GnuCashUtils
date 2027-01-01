using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Home;
using GnuCashUtils.Reporting;
using NSubstitute;
using Splat;

namespace GnuCashUtils.UiTests.Home;

public class MainWindowTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void SelectedNavItemIsReadableOnTheBrandSidebar()
    {
        Locator.CurrentMutable.Register(() => new ReportingScreenViewModel([]), typeof(ReportingScreenViewModel));
        Locator.CurrentMutable.Register(() => new ReportingScreen(), typeof(IViewFor<ReportingScreenViewModel>));
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig { Database = "/books/home.gnucash" });
        var toasts = new ToastService();
        var vm = new MainWindowViewModel(config, Substitute.For<IAccountStore>(), toasts);
        var window = new MainWindow { ViewModel = vm, Width = 1100, Height = 600 };
        window.Show();

        vm.SelectedNavItem = vm.NavItems.Single(n => n.Key == "reporting");
        toasts.Success("Backed up");
        UiTestHelpers.Pump(40);
        output.WriteLine($"Screenshot: {window.SaveScreenshot("main-window")}");

        var selected = window.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.IsSelected);
        selected.GetVisualDescendants().OfType<TextBlock>()
            .Should().OnlyContain(t => ((ISolidColorBrush)t.Foreground!).Color == Colors.White);
    }
}

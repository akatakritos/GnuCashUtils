using Avalonia;
using Avalonia.Headless;
using ReactiveUI.Avalonia.Reactive;
using GnuCashUtils.UiTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
// ReactiveUI's builder runs once per process and binds RxSchedulers.MainThreadScheduler to the dispatcher
// that exists at that moment. With the default per-test isolation each test gets a new application and
// dispatcher, so every test after the first would schedule onto a dead one.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]

namespace GnuCashUtils.UiTests;

/// <summary>
/// Boots the real <see cref="App"/> (so FluentTheme, DataGrid styles and fonts match the desktop app)
/// on the headless platform. Skia rendering is enabled so tests can capture screenshots.
/// </summary>
public class TestAppBuilder
{
    static TestAppBuilder()
    {
        // Tests assert on currency text like "$4.97". CI runners use the invariant culture ("¤"), so pin en-US.
        var us = new System.Globalization.CultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = us;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = us;
        System.Globalization.CultureInfo.CurrentCulture = us;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .UseReactiveUI(_ => { });
}

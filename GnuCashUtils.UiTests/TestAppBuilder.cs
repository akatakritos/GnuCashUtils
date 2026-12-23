using Avalonia;
using Avalonia.Headless;
using Avalonia.ReactiveUI;
using GnuCashUtils.UiTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace GnuCashUtils.UiTests;

/// <summary>
/// Boots the real <see cref="App"/> (so FluentTheme, DataGrid styles and fonts match the desktop app)
/// on the headless platform. Skia rendering is enabled so tests can capture screenshots.
/// </summary>
public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .UseReactiveUI();
}

using System.Runtime.CompilerServices;
using ReactiveUI.Reactive.Builder;

namespace GnuCashUtils.Tests;

/// <summary>
/// ReactiveUI.Validation finds property observers through ReactiveUI's service registrations, which the app sets up in
/// <c>UseReactiveUI</c>. Do the same once for the unit tests (the UI tests get it from <c>TestAppBuilder</c>).
/// </summary>
internal static class TestInitialization
{
    [ModuleInitializer]
    internal static void Initialize() => RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
}

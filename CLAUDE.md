# GnuCashUtils

Tool for adding features to manage sqlite based gnucash files in an easier way

This project uses a CLI ticket system for task management. Run `tk help` when you need to use it.

## Debugging from logs

The GUI writes Serilog output (Debug level, includes SQL queries and MediatR request logging) to a daily rolling file: `<config dir>/logs/gnucashutils-YYYYMMDD.log`. The config dir is `$GNUCASHUTILS_CONFIG_DIR` if set (the dev launch profile uses `dev/home/`, gitignored), else `$XDG_CONFIG_HOME/GnuCashUtils`, else `~/.config/GnuCashUtils`. `config.yml` and `rules.yml` live there too; sample copies for dev are in `dev/sample/`. Last 7 days are kept. When the user reports a crash or odd behaviour, read the newest file there before guessing. CLI mode logs to stderr only.

## Worktrees

`dev/home/` (config, rules, test database) is gitignored, so a fresh git worktree won't have it. After creating a worktree, run `just init-worktree` from inside it to copy `dev/home/` from the primary checkout (logs are skipped). Run `just` to see other common recipes (`build`, `test`, `publish`, `backup`).

## ReactiveUI gotcha: `Execute()` is cold

`command.Execute()` does nothing until subscribed. For fire-and-forget use `.Execute().Subscribe(_ => { }, _ => { })` (see `MainWindowViewModel`) and log failures via `ThrownExceptions`.

## Architecture

- MVVM using ReactiveUI
- Organize by features: FeatureA folder, with FeatureA.axaml and FeatureAViewModel.cs

## Tech Stack

- .NET 10 / Avalonia 12 desktop app
- ReactiveUI 28, **System.Reactive flavour** (`ReactiveUI.Reactive` / `ReactiveUI.Avalonia.Reactive`), with ReactiveUI.SourceGenerators (`[Reactive]` attribute for reactive properties) brought in transitively
  - **IMPORTANT:** Classes using `[Reactive]` must be declared `partial` — the source generator silently produces no output without it, and `WhenAnyValue` will not receive property change notifications
- MediatR for commands/queries (handlers live in the same file as the ViewModel)
- Dapper for SQL queries against the SQLite GnuCash database
- `IDbConnectionFactory` / `SqliteConnectionFactory` for DB access — always resolve via DI

## Adding a New Window

1. Create `FeatureName/FeatureNameWindow.axaml` (root element `<Window>`) and `FeatureNameWindow.axaml.cs` (extends `ReactiveWindow<FeatureNameWindowViewModel>`)
2. Create `FeatureName/FeatureNameWindowViewModel.cs` (extends `ViewModelBase`)
3. Register in `Program.cs`: `services.AddTransient<IViewFor<FeatureNameWindowViewModel>, FeatureNameWindow>()`
4. Open it from another ViewModel using `IViewLocator` (see `MainWindowViewModel.cs` for the pattern)

## CLI (headless) commands

Running the executable with any arguments enters CLI mode instead of the GUI (`Program.Main` → `Cli/CliApp.cs`), using System.CommandLine.

- Core services (MediatR, DB, config, `IStockFetcher`) are registered in `Core/CoreServices.cs` and shared by the GUI and CLI — never register Avalonia/UI types there
- Each feature builds its own `Command` next to its code (e.g. `Prices/PricesCommand.cs`) and is added in `CliApp.Run`
- In a command action: wrap the body in `cli.Guard(...)`, get services from `cli.BuildServices(parseResult)`, do the work through MediatR, write results to `cli.Out` and problems to `cli.Err`
- Return `ExitCodes` values; throw `CliException` for user-facing errors. Logs go to stderr at Error level unless `--verbose`
- Test end-to-end with `new CliApp(stringWriterOut, stringWriterErr, services => /* replace fakes */)` and `TestGnuCashDb` — see `Cli/CliAppTests.cs`

## Theme

- Base colors are the FluentTheme palette in `App.axaml`; everything else (Fluent resource overrides, shared classes) is in `Theme/AppTheme.axaml`. The app is light-only
- Don't put colors in screens. Use the classes listed at the top of `AppTheme.axaml`: `accent` on the screen's main action, `flat` buttons, `error`/`muted` text, `card` borders, `compact` DataGrids, `CellStyleClasses="Number"`
- To restyle a built-in control, override its Fluent resource key before writing a style or template

## File Picker

Use `StorageProvider.OpenFilePickerAsync` in code-behind (not ViewModel) — see `MainWindow.axaml.cs`.

## DataGrid with Dynamic Columns

When CSV/data columns are not known at compile time, create `DataGridTextColumn` objects in code-behind and add them to `DataGrid.Columns`. Use index binding: `new Binding("[0]")` etc. when ItemsSource is `IEnumerable<string[]>`. Watch a reactive `Headers` property and call a `RebuildColumns` method — see `CategorizationWindow.axaml.cs`.

## Tests

- Test project: `GnuCashUtils.Tests/`
- Framework: xunit + AwesomeAssertions
- File fixtures: place CSV/data files in `GnuCashUtils.Tests/Fixtures/`, mark them `CopyToOutputDirectory="PreserveNewest"` in the csproj, and use `Fixtures.File("name.csv")` to resolve the runtime path
- `Fixtures` class is globally imported via `<Using Include="GnuCashUtils.Tests"/>` in the test csproj — no per-file using needed

### Handler tests against SQLite

`TestGnuCashDb` (in `GnuCashUtils.Tests/`) creates a temp SQLite file with the real GnuCash table schemas and fluent `With*` seed methods. Use it to test MediatR handlers' SQL for real — see `Prices/SavePricesHandlerTests.cs`.

## UI Tests (Avalonia Headless)

- Project: `GnuCashUtils.UiTests/`, separate from the unit tests. Run with `dotnet test GnuCashUtils.UiTests`
- Uses `[AvaloniaFact]` (not `[Fact]`) so the test runs on the Avalonia UI thread. `TestAppBuilder` boots the real `App` (Fluent theme, DataGrid styles, fonts) with Skia rendering
- Construct the screen with a real ViewModel and a mocked `IMediator`, then `UiTestHelpers.ShowInWindow(screen)`. Default window size approximates the content area of MainWindow (920x450)
- Commands run on the thread pool and results are marshalled to the dispatcher, so use `UiTestHelpers.PumpUntil(() => condition)` instead of asserting immediately
- `window.SaveScreenshot("name")` writes PNGs to `GnuCashUtils.UiTests/screenshots/` (gitignored). Look at them after UI changes — layout problems (clipped columns, invisible text) pass assertions but show up in screenshots
- Unit tests use `ImmediateScheduler` for `RxSchedulers.MainThreadScheduler`, which hides ordering bugs that only appear with the real dispatcher. Headless tests catch these
- Find controls by `x:Name` with `screen.Find<T>("Name")`
- DataGrid keeps recycled row containers in the visual tree (hidden) after items shrink — use `grid.VisibleRows()`, which filters by `IsVisible`

## DataGrid gotchas

- Right-align numeric cells with `CellStyleClasses="Number"` (styled in `AppTheme.axaml`), not `HorizontalContentAlignment="Right"` — the latter sizes the TextBlock to its content and recycled cells then clip longer values (e.g. "$140.0")

## Dapper

`Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true` is set globally — SQL `column_name` maps to C# `ColumnName` automatically.

## MediatR

Non-trivial IO (file or database) should be done in a MediatR command or query

Put the request/command and its handler in the same file

## DynamicData

DynamicData is referenced directly (ReactiveUI 28 no longer brings it). It comes with two `Count()` operators:
- `System.Reactive.Linq` / standard Rx.NET `Count()` — counts total emissions, not useful for change sets
- `DynamicData.Aggregation.Count()` — counts items currently passing through a change set pipeline

Always `using DynamicData.Aggregation;` when using `Count()` on a DynamicData pipeline, otherwise you get the Rx.NET version which doesn't do what you want.

## Testing

We use AwesomeAssertions (previously called FluentAssertions)

Generally mock calls to mediatr when testing view models

### Fixture class pattern for ViewModel tests

For ViewModel tests with multiple dependencies, use an inner `Fixture` class that holds the mocks and a fluent builder. Example pattern:

```csharp
public class MyViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public IMediator MockMediator = Substitute.For<IMediator>();
        // ... other mocks ...

        public Fixture WithSomething(SomeConfig config) { /* mutate state */ return this; }

        public MyViewModel BuildSubject()
        {
            // wire up mocks
            var vm = new MyViewModel(MockMediator, ...);
            // Register no-op handlers for any Interactions, so tests that don't
            // care about them don't crash. Tests can override by registering their
            // own handler after BuildSubject() — the last-registered handler wins.
            vm.SomeInteraction.RegisterHandler(ctx => ctx.SetOutput(default));
            vm.Activator.Activate();
            return vm;
        }
    }
}
```

Key points:
- **Default to the happy path** — `AppConfig` and other state should be pre-populated with valid defaults so `BuildSubject()` works without any setup in the common case
- `With*` / `WithNo*` methods mutate fixture state and return `this` for fluent chaining, used only when a test needs to deviate from the happy path: `_fixture.WithNoBanks().BuildSubject()`
- Always register no-op handlers for `Interaction<,>` in `BuildSubject()` to prevent `UnhandledInteractionException` in tests that don't need them; tests that DO care register their own handler after `BuildSubject()` (last-registered wins)
- Expose config objects (e.g. `SampleConfig`) as `public static` so tests can reference them in assertions
- See `CategorizationWindowViewModelTests.cs` for a complete example

## ReactiveUI 28 gotchas

- `ReactiveObject`, `ReactiveCommand`, `RxSchedulers` live in `ReactiveUI.Reactive`; `IViewFor`, `Interaction`, `ObservableAsPropertyHelper`, `WhenAnyValue`, `ToProperty` in `ReactiveUI.Binding.Reactive`; `ReactiveWindow`/`ReactiveUserControl` in `ReactiveUI.Avalonia.Reactive`. All three are global usings in the csproj
- `RxApp` is gone: use `RxSchedulers.MainThreadScheduler` / `RxSchedulers.TaskpoolScheduler`
- `[ObservableAsProperty]` generates a `_{name}Helper` field. Assign it from `ToProperty`: `_fooHelper = obs.ToProperty(this, x => x.Foo, initialValue: ...)`. The `out _fooHelper` form compiles but fails analyzer RXUIBIND021 (it would throw at run time)
- `WhenActivated` blocks take `ContainerDisposable` (`using ReactiveUI.Primitives.Reactive.Disposables;`), not `CompositeDisposable`. Register with `d.Add(subscription)`. Don't import `ReactiveUI.Primitives.Reactive` itself: its LINQ operators clash with System.Reactive's
- `.Switch()` on an `IObservable<IObservable<T>>` can be ambiguous with ReactiveUI.Binding's `ObservedProperty.Switch`. Call `Observable.Switch(source)` instead
- Keep `ReactiveUI.Binding.Avalonia.Reactive` at the same version as the `ReactiveUI.Binding.Reactive` that `ReactiveUI.Reactive` brings. A mismatch throws `MethodAccessException` at startup

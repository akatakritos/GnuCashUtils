using Avalonia.Media.Imaging;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GnuCashUtils.UiTests;

public static class UiTestHelpers
{
    /// <summary>
    /// Screenshots go to GnuCashUtils.UiTests/screenshots (gitignored) so they're easy to find and review.
    /// </summary>
    public static string ScreenshotDir([CallerFilePath] string callerPath = "")
    {
        var dir = callerPath;
        while (!File.Exists(Path.Combine(dir, "GnuCashUtils.UiTests.csproj")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("Could not find UiTests project dir");
        return Directory.CreateDirectory(Path.Combine(dir, "screenshots")).FullName;
    }

    /// <summary>
    /// Default size approximates a screen's content area in MainWindow (1100 wide minus the 180px sidebar).
    /// </summary>
    public static Window ShowInWindow(Control content, int width = 920, int height = 450)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Pump();
        return window;
    }

    /// <summary>
    /// Runs queued dispatcher work and lets background tasks (Task.Run inside commands) complete.
    /// </summary>
    public static void Pump(int rounds = 5)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Pumps the dispatcher until <paramref name="condition"/> is true or the timeout expires.
    /// </summary>
    public static void PumpUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition not met before timeout");
            Pump(1);
        }
        Pump(2);
    }

    public static string? SaveScreenshot(this TopLevel window, string name)
    {
        Pump(2);
        var frame = window.CaptureRenderedFrame();
        if (frame == null) return null;
        var path = Path.Combine(ScreenshotDir(), name + ".png");
        frame.Save(path, new PngBitmapEncoderOptions());
        return path;
    }

    public static T Find<T>(this Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named '{name}'");

    /// <summary>
    /// Rows actually displayed. DataGrid keeps recycled row containers in the visual tree (hidden)
    /// after its items shrink, so filter those out.
    /// </summary>
    public static IEnumerable<DataGridRow> VisibleRows(this DataGrid grid) =>
        grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsVisible);

    public static IEnumerable<string> CellTexts(this DataGridRow row) =>
        row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "");
}

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GnuCashUtils.Core.Toasts;

/// <summary>Overlay that renders the stack of toasts. Its DataContext is the <see cref="IToastService"/>.</summary>
public partial class ToastHost : UserControl
{
    public ToastHost()
    {
        InitializeComponent();
    }

    private void OnDismissClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is IToastService service && (sender as Control)?.DataContext is Toast toast)
            service.Dismiss(toast);
    }
}

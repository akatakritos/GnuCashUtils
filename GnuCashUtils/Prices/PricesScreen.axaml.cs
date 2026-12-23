using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI;

namespace GnuCashUtils.Prices;

public partial class PricesScreen : ReactiveUserControl<PricesScreenViewModel>
{
    public PricesScreen()
    {
        InitializeComponent();
        // Activates the ViewModel when the view is attached, which triggers the initial load
        this.WhenActivated((ContainerDisposable _) => { });
    }
}

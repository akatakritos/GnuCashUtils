using System;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI;

namespace GnuCashUtils.Rules;

public partial class RulesScreen : ReactiveUserControl<RulesScreenViewModel>
{
    public RulesScreen()
    {
        InitializeComponent();
    }

    private async void ChooseCsvButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this)!;
        var result = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a bank CSV to preview the rules against",
            FileTypeFilter =
            [
                new FilePickerFileType("CSV Files") { Patterns = ["*.csv"] },
                new FilePickerFileType("All Files") { Patterns = ["*"] },
            ]
        });

        if (result.Count > 0)
            ViewModel!.PreviewCsvCommand.Execute(result[0].Path.LocalPath).Subscribe(_ => { }, _ => { });
    }}

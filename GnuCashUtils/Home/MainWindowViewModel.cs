using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reactive;
using Avalonia.Controls;
using GnuCashUtils.BulkEdit;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Prices;
using GnuCashUtils.Reporting;
using GnuCashUtils.Rules;
using GnuCashUtils.Tagger;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Serilog;
using Splat;

namespace GnuCashUtils.Home;

public record NavItem(string Key, string Label, string Icon, Type ScreenVmType);

public partial class MainWindowViewModel : ViewModelBase
{
    private static readonly Serilog.ILogger _log = Log.ForContext<MainWindowViewModel>();

    public IReadOnlyList<NavItem> NavItems { get; } =
    [
        new("bulk-edit", "Bulk Edit", FontAwesomeIcons.PenToSquare, typeof(BulkEditScreenViewModel)),
        new("categorization", "Categorization", FontAwesomeIcons.FolderTree, typeof(CategorizationScreenViewModel)),
        new("rules", "Rules", FontAwesomeIcons.ListCheck, typeof(RulesScreenViewModel)),
        new("tagger", "Tagger", FontAwesomeIcons.Tags, typeof(TaggerScreenViewModel)),
        new("reporting", "Reports", FontAwesomeIcons.ChartBar, typeof(ReportingScreenViewModel)),
        new("prices", "Prices", FontAwesomeIcons.ChartLine, typeof(PricesScreenViewModel)),
    ];

    [Reactive] public partial NavItem? SelectedNavItem { get; set; }

    /// <summary>The book from config.yml. Fixed for the lifetime of the app.</summary>
    public string GnuCashFile { get; }

    public IToastService Toasts { get; }

    public ReactiveCommand<Unit, Unit> BackupCommand { get; }

    public MainWindowViewModel(IDbConnectionFactory? dbConnectionFactory = null, IConfigService? configService = null,
        IAccountStore? store = null, IToastService? toasts = null, IRuleDraftService? ruleDrafts = null)
    {
        Toasts = toasts ?? Locator.Current.GetService<IToastService>() ?? new ToastService();
        dbConnectionFactory ??= Locator.Current.GetService<IDbConnectionFactory>()!;
        configService ??= Locator.Current.GetService<IConfigService>()!;
        store ??= Locator.Current.GetService<IAccountStore>()!;
        ruleDrafts ??= Locator.Current.GetService<IRuleDraftService>();
        GnuCashFile = configService!.CurrentConfig.Database;
        dbConnectionFactory.SetDatabase(GnuCashFile);

        // "Create rule from row" in the categorization grid asks for the rules editor to be shown
        ruleDrafts?.Drafts.Subscribe(_ => SelectedNavItem = NavItems.First(n => n.Key == "rules"));

        var loadAccounts = ReactiveCommand.CreateFromTask(() => store.Load());
        loadAccounts.ThrownExceptions.Subscribe(ex => _log.Error(ex, "Failed to load accounts"));
        loadAccounts.Execute().Subscribe(_ => { }, _ => { });

        BackupCommand = ReactiveCommand.CreateRunInBackground(() =>
        {
            var ext = Path.GetExtension(GnuCashFile);
            var newPath = Path.ChangeExtension(GnuCashFile, DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ext);
            File.Copy(GnuCashFile, newPath, overwrite: false);
            Toasts.Success("Backed up to " + newPath);
        });
        BackupCommand.ThrownExceptions.Subscribe(ex =>
        {
            _log.Error(ex, "Backup failed");
            Toasts.Error("Backup failed: " + ex.Message, persistent: true);
        });
    }
}
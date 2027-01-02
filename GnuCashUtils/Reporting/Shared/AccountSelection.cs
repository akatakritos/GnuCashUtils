using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reactive;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using GnuCashUtils.Core;

namespace GnuCashUtils.Reporting.Shared;

public partial class AccountChoice : ViewModelBase
{
    public ReportAccount Account { get; }
    public string FullName => Account.FullName;

    [Reactive] public partial bool IsSelected { get; set; }

    public AccountChoice(ReportAccount account, bool isSelected = true)
    {
        Account = account;
        IsSelected = isSelected;
    }
}

/// <summary>
/// A list of accounts to tick. Everything starts selected. The filter box narrows the list, and All / None act on what's shown.
/// </summary>
public partial class AccountSelection : ViewModelBase
{
    /// <summary>Every account that can be picked.</summary>
    public ObservableCollection<AccountChoice> Items { get; } = [];

    /// <summary>The accounts matching <see cref="Filter"/>. This is what the list shows.</summary>
    public ObservableCollection<AccountChoice> Visible { get; } = [];

    [Reactive] public partial string Filter { get; set; }
    [Reactive] public partial int SelectedCount { get; set; }
    [Reactive] public partial string Summary { get; set; }

    public ReactiveCommand<Unit, Unit> SelectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectNoneCommand { get; }

    public IReadOnlyList<ReportAccount> SelectedAccounts =>
        Items.Where(i => i.IsSelected).Select(i => i.Account).ToList();

    public AccountSelection()
    {
        Filter = "";
        Summary = "No accounts";
        SelectAllCommand = ReactiveCommand.Create(() => SetVisible(true));
        SelectNoneCommand = ReactiveCommand.Create(() => SetVisible(false));
        this.WhenAnyValue(x => x.Filter).Subscribe(_ => RefreshVisible());
    }

    /// <summary>
    /// Replaces the list. Accounts that were already unticked stay unticked, so coming back to the report
    /// doesn't throw away the choice; anything new starts ticked.
    /// </summary>
    public void Load(IEnumerable<ReportAccount> accounts)
    {
        var unticked = Items.Where(i => !i.IsSelected).Select(i => i.Account.Guid).ToHashSet();

        foreach (var old in Items) old.PropertyChanged -= OnChoiceChanged;
        Items.Clear();
        foreach (var account in accounts)
        {
            var choice = new AccountChoice(account, !unticked.Contains(account.Guid));
            choice.PropertyChanged += OnChoiceChanged;
            Items.Add(choice);
        }

        RefreshVisible();
        Recount();
    }

    private void OnChoiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountChoice.IsSelected)) Recount();
    }

    private void SetVisible(bool selected)
    {
        foreach (var choice in Visible) choice.IsSelected = selected;
    }

    private void RefreshVisible()
    {
        var filter = (Filter ?? "").Trim();
        var matching = filter.Length == 0
            ? Items.ToList()
            : Items.Where(i => i.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        Visible.Clear();
        foreach (var choice in matching) Visible.Add(choice);
    }

    private void Recount()
    {
        SelectedCount = Items.Count(i => i.IsSelected);
        Summary = Items.Count == 0 ? "No accounts" : $"{SelectedCount} of {Items.Count} selected";
    }
}

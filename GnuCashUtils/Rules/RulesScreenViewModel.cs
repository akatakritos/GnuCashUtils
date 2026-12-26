using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using DynamicData;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using MediatR;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Serilog;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Rules;

/// <summary>
/// Edits rules.yml as a table: one row per rule, edited in place. Rows are in priority order (the first match wins).
/// Saving is blocked while any row has a problem.
/// </summary>
public partial class RulesScreenViewModel : ViewModelBase
{
    private static readonly ILogger _log = Log.ForContext<RulesScreenViewModel>();

    private readonly IMediator _mediator;
    private readonly IRulesService _rulesService;
    private readonly IConfigService _configService;
    private readonly IToastService _toasts;

    private string _savedYaml = "";
    private HashSet<string> _accountNames = [];
    private bool _loading;

    public ObservableCollection<RuleRowViewModel> Rules { get; } = [];

    [Reactive] public partial RuleRowViewModel? SelectedRule { get; set; }

    /// <summary>The table differs from what is on disk.</summary>
    [Reactive] public partial bool IsDirty { get; set; }

    /// <summary>At least one row has a problem, so saving is blocked.</summary>
    [Reactive] public partial bool HasProblems { get; set; }

    /// <summary>Why rules.yml on disk could not be loaded, if it couldn't. Empty when it loaded fine.</summary>
    [Reactive] public partial string DiskProblems { get; set; } = "";

    [ObservableAsProperty] public partial IReadOnlyCollection<Account> Accounts { get; }

    /// <summary>Bank names for the bank column. The empty entry means any bank.</summary>
    public IReadOnlyList<string> BankChoices { get; }

    public ReactiveCommand<Unit, Unit> AddRuleCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteRuleCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveUpCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveDownCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> ReloadCommand { get; }

    public RulesScreenViewModel(IMediator mediator, IRulesService rulesService, IConfigService configService,
        IAccountStore store, IToastService toasts)
    {
        _mediator = mediator;
        _rulesService = rulesService;
        _configService = configService;
        _toasts = toasts;

        BankChoices = new[] { "" }.Concat(configService.CurrentConfig.Banks.Select(b => b.Name)).ToList();

        _accountsHelper = store.Accounts
            .Connect()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .ToSortedCollection(x => x.FullName)
            .ToProperty(this, x => x.Accounts, initialValue: []);

        this.WhenAnyValue(x => x.Accounts).Subscribe(accounts =>
        {
            _accountNames = accounts.Select(a => a.FullName).ToHashSet();
            Revalidate();
        });

        var hasSelection = this.WhenAnyValue(x => x.SelectedRule).Select(r => r is not null);
        var moved = new Subject<Unit>();
        Rules.CollectionChanged += (_, _) => moved.OnNext(Unit.Default);
        var canMoveUp = this.WhenAnyValue(x => x.SelectedRule).Select(_ => Unit.Default).Merge(moved)
            .Select(_ => SelectedRule is not null && Rules.IndexOf(SelectedRule) > 0);
        var canMoveDown = this.WhenAnyValue(x => x.SelectedRule).Select(_ => Unit.Default).Merge(moved)
            .Select(_ => SelectedRule is not null && Rules.IndexOf(SelectedRule) is var i && i >= 0 && i < Rules.Count - 1);
        var canSave = this.WhenAnyValue(x => x.IsDirty, x => x.HasProblems, (dirty, problems) => dirty && !problems);

        AddRuleCommand = ReactiveCommand.Create(AddRule);
        DeleteRuleCommand = ReactiveCommand.Create(DeleteRule, hasSelection);
        MoveUpCommand = ReactiveCommand.Create(() => MoveSelected(-1), canMoveUp);
        MoveDownCommand = ReactiveCommand.Create(() => MoveSelected(1), canMoveDown);
        SaveCommand = ReactiveCommand.CreateFromTask(Save, canSave);
        ReloadCommand = ReactiveCommand.Create(LoadFromDisk);

        foreach (var command in new[] { AddRuleCommand, DeleteRuleCommand, MoveUpCommand, MoveDownCommand, SaveCommand, ReloadCommand })
            command.ThrownExceptions.Subscribe(ex => _log.Error(ex, "Rules editor command failed"));

        Rules.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (RuleRowViewModel row in e.NewItems)
                    row.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName != nameof(RuleRowViewModel.Problems)) OnEdited();
                    };
            OnEdited();
        };

        LoadFromDisk();
    }

    private void AddRule()
    {
        var row = new RuleRowViewModel { Name = UniqueName("new rule") };
        Rules.Add(row);
        SelectedRule = row;
    }

    private void DeleteRule()
    {
        if (SelectedRule is null) return;
        var index = Rules.IndexOf(SelectedRule);
        Rules.RemoveAt(index);
        SelectedRule = Rules.Count == 0 ? null : Rules[Math.Min(index, Rules.Count - 1)];
    }

    private void MoveSelected(int delta)
    {
        if (SelectedRule is null) return;
        var row = SelectedRule;
        var index = Rules.IndexOf(row);
        var target = index + delta;
        if (target < 0 || target >= Rules.Count) return;

        // Remove + insert rather than Move: the DataGrid does not redraw for ObservableCollection.Move
        Rules.RemoveAt(index);
        Rules.Insert(target, row);
        SelectedRule = row;
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        for (var n = 2; Rules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{baseName} {n}";
        return name;
    }

    /// <summary>Re-reads rules.yml, discarding edits. If the file is broken the last good rules are shown with a note.</summary>
    private void LoadFromDisk()
    {
        var loaded = _rulesService.Reload();
        DiskProblems = loaded.HasProblems
            ? "rules.yml was not loaded (showing the last good rules):\n" + string.Join("\n", loaded.Problems.Select(p => "  - " + p))
            : "";

        _loading = true;
        try
        {
            Rules.Clear();
            foreach (var rule in loaded.Rules) Rules.Add(RuleRowViewModel.From(rule));
            SelectedRule = Rules.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        _savedYaml = RuleYaml.Serialize(loaded.Rules);
        OnEdited();
    }

    private async Task Save()
    {
        var rules = Revalidate();
        if (HasProblems) return;

        await _mediator.Send(new SaveRules(rules));
        _savedYaml = RuleYaml.Serialize(rules);
        IsDirty = false;
        _toasts.Success($"Saved {rules.Count} rule(s)");
    }

    private void OnEdited()
    {
        if (!_loading) Revalidate();
    }

    /// <summary>Refreshes every row's problems and the dirty/problem flags. Returns the rules the table describes.</summary>
    private List<Rule> Revalidate()
    {
        var banks = _configService.CurrentConfig.Banks.Select(b => b.Name).ToList();
        var names = Rules.Select(r => r.Name.Trim()).Where(n => n.Length > 0)
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rules = new List<Rule>();
        foreach (var row in Rules)
        {
            var messages = new List<string>();
            var rule = row.ToRule(messages);
            rules.Add(rule);

            messages.AddRange(rule.Validate(banks));
            if (names.Contains(rule.Name)) messages.Add("the name is used by another rule");
            if (rule.Account.Length > 0 && _accountNames.Count > 0 && !_accountNames.Contains(rule.Account))
                messages.Add($"account '{rule.Account}' is not in the chart of accounts");
            row.Problems = string.Join("; ", messages);
        }

        HasProblems = Rules.Any(r => r.Problems.Length > 0);
        IsDirty = RuleYaml.Serialize(rules) != _savedYaml;
        return rules;
    }
}

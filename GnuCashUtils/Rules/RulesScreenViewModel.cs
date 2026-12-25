using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using MediatR;
using ReactiveUI;
using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI.SourceGenerators;
using Serilog;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Rules;

/// <summary>One line of the test panel's evaluation trace.</summary>
public sealed record TraceLine(string Rule, string Status, string Detail);

/// <summary>A row of a preview CSV that a rule caught.</summary>
public sealed record PreviewRow(DateOnly Date, string Description, decimal Amount, string Result);

/// <summary>How many rows of the preview CSV a rule fired for, and which.</summary>
public sealed record PreviewStat(string Rule, int Hits, IReadOnlyList<PreviewRow> Rows);

public partial class RulesScreenViewModel : ViewModelBase, IActivatableViewModel
{
    private static readonly ILogger _log = Log.ForContext<RulesScreenViewModel>();

    private readonly IMediator _mediator;
    private readonly IRulesService _rulesService;
    private readonly IConfigService _configService;
    private readonly IToastService _toasts;
    private readonly IRuleDraftService _drafts;

    private readonly BehaviorSubject<bool> _canSave = new(false);
    private readonly Subject<Unit> _selectionOrOrderChanged = new();
    private HashSet<string> _accountNames = [];
    private string _savedYaml = "";
    private bool _revalidating;
    private List<Rule> _validRules = [];
    private readonly Dictionary<RuleItemViewModel, IDisposable> _itemSubscriptions = [];

    public ObservableCollection<RuleItemViewModel> Rules { get; } = [];

    [Reactive] public partial RuleItemViewModel? SelectedRule { get; set; }

    /// <summary>The editor differs from what is on disk (or cannot be turned into rules yet).</summary>
    [Reactive] public partial bool IsDirty { get; set; }

    /// <summary>At least one rule has an error. Saving is blocked until they are fixed.</summary>
    [Reactive] public partial bool HasErrors { get; set; }

    [Reactive] public partial string StatusMessage { get; set; } = "";

    /// <summary>Set when rules.yml on disk currently has problems (so the editor is not showing it).</summary>
    [Reactive] public partial string DiskProblems { get; set; } = "";

    public IReadOnlyList<string> BankNames => _configService.CurrentConfig.Banks.Select(b => b.Name).ToList();

    [ObservableAsProperty] public partial IReadOnlyCollection<Account> Accounts { get; }

    // ---- test panel ----
    [Reactive] public partial string TestDescription { get; set; } = "";

    /// <summary>Normalized: positive is money spent, negative is money received.</summary>
    [Reactive] public partial string TestAmount { get; set; } = "";

    [Reactive] public partial string TestBank { get; set; } = "";
    [Reactive] public partial string TestResult { get; set; } = "";
    [Reactive] public partial string TestMessage { get; set; } = "";
    public ObservableCollection<TraceLine> TestTrace { get; } = [];

    // ---- CSV preview ----
    [Reactive] public partial string PreviewMessage { get; set; } = "";
    [Reactive] public partial string PreviewFile { get; set; } = "";
    public ObservableCollection<PreviewStat> PreviewStats { get; } = [];
    public ObservableCollection<PreviewRow> PreviewRows { get; } = [];
    [Reactive] public partial PreviewStat? SelectedPreviewStat { get; set; }

    // ---- commands ----
    public ReactiveCommand<Unit, Unit> AddRuleCommand { get; }
    public ReactiveCommand<Unit, Unit> DuplicateRuleCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteRuleCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveUpCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveDownCommand { get; }
    public ReactiveCommand<Unit, Unit> AddActionCommand { get; }
    public ReactiveCommand<RuleActionItemViewModel, Unit> RemoveActionCommand { get; }
    public ReactiveCommand<RuleActionItemViewModel, Unit> MoveActionUpCommand { get; }
    public ReactiveCommand<RuleActionItemViewModel, Unit> MoveActionDownCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> ReloadCommand { get; }
    public ReactiveCommand<string, Unit> PreviewCsvCommand { get; }

    /// <summary>
    /// rules.yml changed on disk while there are unsaved edits. The input describes the situation; the answer is
    /// true to reload from disk (discarding edits) or false to keep editing.
    /// </summary>

    public ViewModelActivator Activator { get; } = new();

    public RulesScreenViewModel(IMediator mediator, IRulesService rulesService, IConfigService configService,
        IAccountStore store, IToastService toasts, IRuleDraftService drafts)
    {
        _mediator = mediator;
        _rulesService = rulesService;
        _configService = configService;
        _toasts = toasts;
        _drafts = drafts;

        _accountsHelper = store.Accounts
            .Connect()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .ToSortedCollection(x => x.FullName)
            .ToProperty(this, x => x.Accounts, initialValue: []);

        var hasSelection = this.WhenAnyValue(x => x.SelectedRule).Select(r => r is not null);
        var canMoveUp = Observable.Merge(_selectionOrOrderChanged, this.WhenAnyValue(x => x.SelectedRule).Select(_ => Unit.Default))
            .Select(_ => SelectedRule is not null && Rules.IndexOf(SelectedRule) > 0);
        var canMoveDown = Observable.Merge(_selectionOrOrderChanged, this.WhenAnyValue(x => x.SelectedRule).Select(_ => Unit.Default))
            .Select(_ => SelectedRule is not null && Rules.IndexOf(SelectedRule) is var i && i >= 0 && i < Rules.Count - 1);

        AddRuleCommand = ReactiveCommand.Create(() => { AddRule(); });
        DuplicateRuleCommand = ReactiveCommand.Create(DuplicateRule, hasSelection);
        DeleteRuleCommand = ReactiveCommand.Create(DeleteRule, hasSelection);
        MoveUpCommand = ReactiveCommand.Create(() => MoveSelected(-1), canMoveUp);
        MoveDownCommand = ReactiveCommand.Create(() => MoveSelected(1), canMoveDown);
        AddActionCommand = ReactiveCommand.Create(AddAction, hasSelection);
        RemoveActionCommand = ReactiveCommand.Create<RuleActionItemViewModel>(a => SelectedRule?.Actions.Remove(a));
        MoveActionUpCommand = ReactiveCommand.Create<RuleActionItemViewModel>(a => MoveAction(a, -1));
        MoveActionDownCommand = ReactiveCommand.Create<RuleActionItemViewModel>(a => MoveAction(a, 1));
        SaveCommand = ReactiveCommand.CreateFromTask(Save, _canSave);
        ReloadCommand = ReactiveCommand.Create(LoadFromDisk);
        PreviewCsvCommand = ReactiveCommand.CreateFromTask<string>(PreviewCsv);

        foreach (var command in new IHandleObservableErrors[]
                 {
                     AddRuleCommand, DuplicateRuleCommand, DeleteRuleCommand, MoveUpCommand, MoveDownCommand,
                     AddActionCommand, RemoveActionCommand, MoveActionUpCommand, MoveActionDownCommand,
                     SaveCommand, ReloadCommand, PreviewCsvCommand
                 })
            command.ThrownExceptions.Subscribe(ex => _log.Error(ex, "Rules screen command failed"));

        SaveCommand.ThrownExceptions.Subscribe(ex => _toasts.Error("Could not save rules: " + ex.Message, persistent: true));
        PreviewCsvCommand.ThrownExceptions.Subscribe(ex => PreviewMessage = "Could not read the CSV: " + ex.Message);

        Rules.CollectionChanged += (_, e) =>
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Reset:
                    foreach (var subscription in _itemSubscriptions.Values) subscription.Dispose();
                    _itemSubscriptions.Clear();
                    break;
                case NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace:
                    foreach (RuleItemViewModel item in e.OldItems ?? Array.Empty<RuleItemViewModel>())
                        if (_itemSubscriptions.Remove(item, out var old)) old.Dispose();
                    foreach (RuleItemViewModel item in e.NewItems ?? Array.Empty<RuleItemViewModel>())
                        _itemSubscriptions[item] = item.Edited.Subscribe(_ => Revalidate());
                    break;
            }

            _selectionOrOrderChanged.OnNext(Unit.Default);
            Revalidate();
        };

        this.WhenAnyValue(x => x.TestDescription, x => x.TestAmount, x => x.TestBank, (_, _, _) => Unit.Default)
            .Skip(1)
            .Subscribe(_ => RunTest());

        this.WhenAnyValue(x => x.SelectedPreviewStat)
            .Subscribe(stat =>
            {
                PreviewRows.Clear();
                foreach (var row in stat?.Rows ?? []) PreviewRows.Add(row);
            });

        this.WhenAnyValue(x => x.Accounts)
            .Subscribe(accounts =>
            {
                _accountNames = accounts.Select(a => a.FullName).ToHashSet();
                Revalidate();
            });

        LoadFromDisk();

        this.WhenActivated((ContainerDisposable d) =>
        {
            d.Add(_drafts.Drafts
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => TakeDraft()));

            // The editor may have been asked for a draft before it existed or was visible
            TakeDraft();
        });
    }

    // ------------------------------------------------------------------------------------------------------
    // Loading and external changes
    // ------------------------------------------------------------------------------------------------------

    private void LoadFrom(IReadOnlyList<Rule> rules)
    {
        _revalidating = true;
        try
        {
            Rules.Clear();
            foreach (var rule in rules) Rules.Add(RuleItemViewModel.From(rule));
            SelectedRule = Rules.FirstOrDefault();
        }
        finally
        {
            _revalidating = false;
        }

        _savedYaml = RuleYaml.Serialize(rules);
        Revalidate();
    }

    /// <summary>Re-reads rules.yml. If the file is broken the editor keeps the last good rules and says why.</summary>
    private void LoadFromDisk()
    {
        var loaded = _rulesService.Reload();
        DiskProblems = loaded.HasErrors
            ? "rules.yml has problems and was not loaded:\n" + string.Join("\n", loaded.Problems.Select(p => "  - " + p))
            : "";
        LoadFrom(loaded.Rules);
    }

    private void TakeDraft()
    {
        if (_drafts.TakePending() is { } draft) StartFromDraft(draft);
    }

    /// <summary>Appends a new rule prefilled from a row the user wants a rule for, and selects it.</summary>
    public void StartFromDraft(RuleDraft draft)
    {
        var item = new RuleItemViewModel { Name = UniqueName(Truncate(draft.Description.Trim(), 40)) };
        item.SetWhen(new DescriptionCondition(draft.Description));
        var action = new RuleActionItemViewModel { Kind = "set_account", Text = draft.Account ?? "" };
        item.Actions.Add(action);
        Rules.Add(item);
        SelectedRule = item;
        StatusMessage = "New rule from the selected row. Adjust the pattern, then save.";
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    // ------------------------------------------------------------------------------------------------------
    // Editing
    // ------------------------------------------------------------------------------------------------------

    private string UniqueName(string baseName)
    {
        if (baseName.Length == 0) baseName = "new rule";
        var name = baseName;
        for (var n = 2; Rules.Any(r => string.Equals(r.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{baseName} {n}";
        return name;
    }

    public RuleItemViewModel AddRule()
    {
        var item = new RuleItemViewModel { Name = UniqueName("new rule") };
        item.Actions.Add(new RuleActionItemViewModel());
        Rules.Add(item);
        SelectedRule = item;
        return item;
    }

    private void DuplicateRule()
    {
        if (SelectedRule is not { } selected) return;
        var copy = selected.Clone(UniqueName(selected.Name.Trim() + " copy"));
        Rules.Insert(Rules.IndexOf(selected) + 1, copy);
        SelectedRule = copy;
    }

    private void DeleteRule()
    {
        if (SelectedRule is not { } selected) return;
        var index = Rules.IndexOf(selected);
        Rules.Remove(selected);
        SelectedRule = Rules.Count == 0 ? null : Rules[Math.Min(index, Rules.Count - 1)];
    }

    private void MoveSelected(int offset)
    {
        if (SelectedRule is not { } selected) return;
        var from = Rules.IndexOf(selected);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Rules.Count) return;

        // Not Rules.Move: the DataGrid does not redraw its rows for a Move notification (the collection is right but
        // the grid keeps showing the old order), so reorder with a remove and an insert, which it handles.
        Rules.RemoveAt(from);
        Rules.Insert(to, selected);
        SelectedRule = selected;
        _selectionOrOrderChanged.OnNext(Unit.Default);
    }

    private void AddAction() => SelectedRule?.Actions.Add(new RuleActionItemViewModel { Kind = "set_account" });

    private void MoveAction(RuleActionItemViewModel action, int offset)
    {
        if (SelectedRule is not { } rule) return;
        var from = rule.Actions.IndexOf(action);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= rule.Actions.Count) return;
        rule.Actions.Move(from, to);
    }

    // ------------------------------------------------------------------------------------------------------
    // Validation
    // ------------------------------------------------------------------------------------------------------

    /// <summary>Rebuilds every rule from its form, validates them together and refreshes derived state.</summary>
    private void Revalidate()
    {
        if (_revalidating) return;
        _revalidating = true;
        try
        {
            var banks = BankNames;
            var built = Rules.Select(item =>
            {
                item.KnownBanks = banks;
                return (Item: item, Build: item.Build());
            }).ToList();
            var rules = built.Where(b => b.Build.Rule is not null).Select(b => b.Build.Rule!).ToList();
            var validation = RuleValidator.Validate(rules, banks);

            foreach (var (item, build) in built)
            {
                var problems = new List<RuleProblem>(build.Problems);
                if (build.Rule is not null)
                {
                    problems.AddRange(validation.Where(p => string.Equals(p.Rule, build.Rule.Name, StringComparison.OrdinalIgnoreCase)));
                    if (_accountNames.Count > 0)
                    {
                        problems.AddRange(build.Rule.Then.OfType<SetAccountAction>()
                            .Where(a => !_accountNames.Contains(a.Account))
                            .Select(a => RuleProblem.Warning(build.Rule.Name, $"account '{a.Account}' is not in the chart of accounts")));
                    }
                }

                item.ApplyDerived(build.Rule, problems);
            }

            // Validator problems that name no rule in the form (shouldn't happen, but never lose one)
            var unattributed = validation.Where(p => p.Rule is null).ToList();

            HasErrors = built.Any(b => b.Item.HasErrors) || unattributed.Any(p => p.Severity == ProblemSeverity.Error);
            _validRules = rules;
            var unbuildable = built.Any(b => b.Build.Rule is null);
            IsDirty = unbuildable || RuleYaml.Serialize(rules) != _savedYaml;
            _canSave.OnNext(IsDirty && !HasErrors);
        }
        finally
        {
            _revalidating = false;
        }

        RunTest();
    }

    // ------------------------------------------------------------------------------------------------------
    // Save
    // ------------------------------------------------------------------------------------------------------

    private async Task Save()
    {
        if (HasErrors) return;
        var rules = _validRules.ToList();

        // Record what we are about to write first, so the file watcher's echo of our own save is recognized
        var previousYaml = _savedYaml;
        _savedYaml = RuleYaml.Serialize(rules);
        try
        {
            await _mediator.Send(new SaveRules(rules));
        }
        catch
        {
            _savedYaml = previousYaml;
            throw;
        }

        StatusMessage = $"Saved {rules.Count} rule(s).";
        _toasts.Success($"Saved {rules.Count} rule(s) to rules.yml");
        Revalidate();
    }

    // ------------------------------------------------------------------------------------------------------
    // Test panel
    // ------------------------------------------------------------------------------------------------------

    private void RunTest()
    {
        TestTrace.Clear();
        TestResult = "";
        TestMessage = "";

        if (TestDescription.Length == 0 && TestAmount.Length == 0) return;
        if (HasErrors)
        {
            TestMessage = "Fix the errors in the rules above to run a test.";
            return;
        }

        decimal amount = 0;
        if (TestAmount.Trim().Length > 0 &&
            !decimal.TryParse(TestAmount.Trim(), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out amount))
        {
            TestMessage = $"'{TestAmount.Trim()}' is not a number.";
            return;
        }

        var bank = TestBank.Trim().Length == 0 ? null : TestBank.Trim();
        var explanation = CompiledRules.Compile(_validRules, optimize: false).Explain(TestDescription, amount, bank);

        foreach (var outcome in explanation.Outcomes)
            TestTrace.Add(new TraceLine(outcome.RuleName, StatusLabel(outcome.Kind), outcome.Detail));

        TestResult = DescribeResult(explanation.Result);
    }

    private static string StatusLabel(RuleOutcomeKind kind) => kind switch
    {
        RuleOutcomeKind.Fired => "Fired",
        RuleOutcomeKind.NoMatch => "Skipped",
        RuleOutcomeKind.Disabled => "Disabled",
        _ => "Not reached",
    };

    /// <summary>The final result of a test, one line.</summary>
    public static string DescribeResult(RowResult result)
    {
        var parts = new List<string>
        {
            $"Account: {result.Account ?? "(none: the classifier decides)"}",
            $"Description: {result.Description}",
        };
        if (result.Memo is not null) parts.Add($"Memo: {result.Memo}");
        if (result.Tags.Count > 0) parts.Add($"Tags: {string.Join(", ", result.Tags)}");
        if (result.Ignore) parts.Add("Ignored: row is left out of the CSV");
        return string.Join("   |   ", parts);
    }

    // ------------------------------------------------------------------------------------------------------
    // CSV preview
    // ------------------------------------------------------------------------------------------------------

    private async Task PreviewCsv(string path)
    {
        PreviewStats.Clear();
        PreviewRows.Clear();
        PreviewFile = path;

        var fileName = Path.GetFileName(path);
        var bank = _configService.CurrentConfig.Banks.FirstOrDefault(b => Regex.IsMatch(fileName, b.Match));
        if (bank is null)
        {
            PreviewMessage = $"No bank configuration matched '{fileName}'. Check config.yml.";
            return;
        }

        if (HasErrors)
        {
            PreviewMessage = "Fix the errors in the rules to preview them.";
            return;
        }

        var csvRows = await _mediator.Send(new ParseCsvRequest(path, bank));
        var compiled = CompiledRules.Compile(_validRules, optimize: false);

        var hits = _validRules.ToDictionary(r => r.Name, _ => new List<PreviewRow>(), StringComparer.OrdinalIgnoreCase);
        var unmatched = new List<PreviewRow>();
        foreach (var row in csvRows)
        {
            var result = compiled.Evaluate(row.Description, CategorizationScreenViewModel.RuleAmount(row.Amount, bank), bank.Name);
            var previewRow = new PreviewRow(row.Date, row.Description, row.Amount, result.Ignore ? "(ignored)" : result.Account ?? "");
            if (result.Trace.Count == 0) unmatched.Add(previewRow);
            foreach (var entry in result.Trace) hits[entry.RuleName].Add(previewRow);
        }

        foreach (var rule in _validRules) PreviewStats.Add(new PreviewStat(rule.Name, hits[rule.Name].Count, hits[rule.Name]));
        PreviewStats.Add(new PreviewStat("(no rule matched)", unmatched.Count, unmatched));
        SelectedPreviewStat = PreviewStats.FirstOrDefault(s => s.Hits > 0) ?? PreviewStats.FirstOrDefault();

        var neverFired = _validRules.Count(r => hits[r.Name].Count == 0);
        PreviewMessage = $"{csvRows.Count} row(s) from {bank.Name}: {csvRows.Count - unmatched.Count} caught by rules, " +
                         $"{unmatched.Count} left to the classifier. {neverFired} rule(s) never fired.";
    }
}

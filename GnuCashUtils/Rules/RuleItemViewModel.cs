using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using GnuCashUtils.Core;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Rules;

/// <summary>Editable form of one <c>then</c> action.</summary>
public partial class RuleActionItemViewModel : ViewModelBase
{
    private readonly Subject<Unit> _edited = new();

    /// <summary>Raised when the user changes anything about this action.</summary>
    public IObservable<Unit> Edited => _edited;

    /// <summary>One of <see cref="RuleYaml.ActionKeys"/>.</summary>
    [Reactive] public partial string Kind { get; set; } = "set_account";

    /// <summary>The value for every action except <c>ignore</c>.</summary>
    [Reactive] public partial string Text { get; set; } = "";

    /// <summary>The value for <c>ignore</c>.</summary>
    [Reactive] public partial bool Ignore { get; set; } = true;

    [ObservableAsProperty] public partial bool IsAccount { get; }
    [ObservableAsProperty] public partial bool IsIgnore { get; }
    [ObservableAsProperty] public partial bool IsText { get; }

    public IReadOnlyList<string> Kinds => RuleYaml.ActionKeys;

    public RuleActionItemViewModel()
    {
        _isAccountHelper = this.WhenAnyValue(x => x.Kind).Select(k => k == "set_account")
            .ToProperty(this, x => x.IsAccount, initialValue: true);
        _isIgnoreHelper = this.WhenAnyValue(x => x.Kind).Select(k => k == "ignore")
            .ToProperty(this, x => x.IsIgnore);
        _isTextHelper = this.WhenAnyValue(x => x.Kind).Select(k => k is not ("set_account" or "ignore"))
            .ToProperty(this, x => x.IsText);

        void Watch<T>(IObservable<T> source) => source.Skip(1).Subscribe(_ => _edited.OnNext(Unit.Default));
        Watch(this.WhenAnyValue(x => x.Kind));
        Watch(this.WhenAnyValue(x => x.Text));
        Watch(this.WhenAnyValue(x => x.Ignore));
    }

    public static RuleActionItemViewModel From(RuleAction action) => action switch
    {
        SetAccountAction a => new RuleActionItemViewModel { Kind = a.Key, Text = a.Account },
        SetDescriptionAction a => new RuleActionItemViewModel { Kind = a.Key, Text = a.Description },
        SetMemoAction a => new RuleActionItemViewModel { Kind = a.Key, Text = a.Memo },
        AddTagAction a => new RuleActionItemViewModel { Kind = a.Key, Text = a.Tag },
        IgnoreAction a => new RuleActionItemViewModel { Kind = a.Key, Ignore = a.Ignore },
        _ => throw new ArgumentException($"Unsupported action {action.GetType().Name}"),
    };

    public RuleActionItemViewModel Clone() => new() { Kind = Kind, Text = Text, Ignore = Ignore };

    /// <summary>The action, or null with a message when the form is incomplete.</summary>
    public (RuleAction? Action, string? Problem) Build()
    {
        var text = Text.Trim();
        if (Kind == "ignore") return (new IgnoreAction(Ignore), null);
        if (text.Length == 0) return (null, $"'{Kind}' needs a value");

        return Kind switch
        {
            "set_account" => (new SetAccountAction(text), null),
            "set_description" => (new SetDescriptionAction(text), null),
            "set_memo" => (new SetMemoAction(text), null),
            "add_tag" => Tag.FromInput(text) is null
                ? (null, $"'{text}' is not a valid tag")
                : (new AddTagAction(text), null),
            _ => (null, $"unknown action '{Kind}'"),
        };
    }
}

/// <summary>
/// Editable form of one rule. The <c>when</c> condition is edited as a tree of rows (<see cref="Tree"/>).
/// </summary>
public partial class RuleItemViewModel : ViewModelBase
{
    private readonly Subject<Unit> _edited = new();
    private bool _syncing;

    /// <summary>Raised when the user changes anything about the rule (not when derived values are refreshed).</summary>
    public IObservable<Unit> Edited => _edited;

    [Reactive] public partial string Name { get; set; } = "";
    [Reactive] public partial string Note { get; set; } = "";
    [Reactive] public partial bool Enabled { get; set; } = true;
    [Reactive] public partial bool Stop { get; set; } = true;

    /// <summary>The condition as rows. The root is an implicit "all".</summary>
    public GroupNodeViewModel Tree { get; } = new();

    /// <summary>Bank names from config.yml, so a row can flag an unknown bank. Set by the screen.</summary>
    public IReadOnlyCollection<string> KnownBanks { get; set; } = [];

    // Derived, refreshed by the screen after every edit
    [Reactive] public partial string WhenSummary { get; set; } = "";
    [Reactive] public partial string ThenSummary { get; set; } = "";
    [Reactive] public partial string ProblemText { get; set; } = "";
    [Reactive] public partial bool HasErrors { get; set; }
    [Reactive] public partial bool HasWarnings { get; set; }

    public ObservableCollection<RuleActionItemViewModel> Actions { get; } = [];

    public RuleItemViewModel()
    {
        void Watch<T>(IObservable<T> source, Action<T>? handler = null) =>
            source.Skip(1).Subscribe(value =>
            {
                if (_syncing) return;
                handler?.Invoke(value);
                _edited.OnNext(Unit.Default);
            });

        Watch(this.WhenAnyValue(x => x.Name));
        Watch(this.WhenAnyValue(x => x.Note));
        Watch(this.WhenAnyValue(x => x.Enabled));
        Watch(this.WhenAnyValue(x => x.Stop));

        Tree.Edited.Subscribe(_ =>
        {
            if (_syncing) return;
            _edited.OnNext(Unit.Default);
        });

        Actions.CollectionChanged += (_, e) =>
        {
            if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace && e.NewItems is not null)
                foreach (RuleActionItemViewModel action in e.NewItems)
                    action.Edited.Subscribe(_ => _edited.OnNext(Unit.Default));
            _edited.OnNext(Unit.Default);
        };
    }

    public static RuleItemViewModel From(Rule rule)
    {
        var item = new RuleItemViewModel { _syncing = true };
        item.Name = rule.Name;
        item.Note = rule.Note ?? "";
        item.Enabled = rule.Enabled;
        item.Stop = rule.Stop;
        item.ShowCondition(rule.When);
        item._syncing = false;
        foreach (var action in rule.Then) item.Actions.Add(RuleActionItemViewModel.From(action));
        return item;
    }

    public RuleItemViewModel Clone(string newName)
    {
        var copy = new RuleItemViewModel { _syncing = true };
        copy.Name = newName;
        copy.Note = Note;
        copy.Enabled = Enabled;
        copy.Stop = Stop;
        copy.ShowCondition(Tree.BuildRoot(KnownBanks).Condition ?? new AllCondition([]));
        copy._syncing = false;
        foreach (var action in Actions) copy.Actions.Add(action.Clone());
        return copy;
    }

    /// <summary>Replaces the whole condition (for example, with a draft from a categorization row).</summary>
    public void SetWhen(Condition condition)
    {
        _syncing = true;
        try
        {
            ShowCondition(condition);
        }
        finally
        {
            _syncing = false;
        }

        _edited.OnNext(Unit.Default);
    }

    // Caller holds _syncing
    private void ShowCondition(Condition condition)
    {
        Tree.Load(condition is AllCondition all ? all.Conditions : [condition]);
    }

    // ---- building ----

    /// <summary>
    /// The rule this form describes, or null when it is incomplete. Problems found while reading the form are
    /// returned either way; deeper checks (bad regex, unknown bank) are the validator's job once there is a rule.
    /// </summary>
    public (Rule? Rule, List<RuleProblem> Problems) Build()
    {
        var problems = new List<RuleProblem>();
        var name = Name.Trim();
        var label = name.Length == 0 ? null : name;
        if (name.Length == 0) problems.Add(RuleProblem.Error(null, "the rule needs a name"));

        // Refreshes the inline messages on the tree's rows; incomplete rows (a bad number) block saving
        var tree = Tree.BuildRoot(KnownBanks);
        foreach (var error in tree.Errors) problems.Add(RuleProblem.Error(label, $"when: {error}"));
        var when = tree.Condition;

        var actions = new List<RuleAction>();
        foreach (var form in Actions)
        {
            var (action, problem) = form.Build();
            if (problem is not null) problems.Add(RuleProblem.Error(label, problem));
            else if (action is not null) actions.Add(action);
        }

        if (problems.Count > 0 || when is null) return (null, problems);
        return (new Rule(name, when, actions, string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(), Enabled, Stop), problems);
    }

    /// <summary>Refreshes the summaries and problem list shown for this rule.</summary>
    public void ApplyDerived(Rule? rule, IReadOnlyCollection<RuleProblem> problems)
    {
        WhenSummary = rule is null ? "(incomplete)" : RuleSummary.Describe(rule.When);
        ThenSummary = rule is null
            ? RuleSummary.DescribeActions(Actions.Select(a => a.Build().Action).OfType<RuleAction>())
            : RuleSummary.DescribeActions(rule.Then);
        ProblemText = string.Join("\n", problems.Select(p => p.Severity == ProblemSeverity.Warning ? $"warning: {p.Message}" : p.Message));
        HasErrors = problems.Any(p => p.Severity == ProblemSeverity.Error);
        HasWarnings = problems.Any(p => p.Severity == ProblemSeverity.Warning);
    }
}

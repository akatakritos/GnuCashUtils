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
/// Editable form of one rule. The <c>when</c> condition is edited as YAML text; the common shape (description regex,
/// amount below/above, one bank) is also available as simple fields that read and write that same text.
/// </summary>
public partial class RuleItemViewModel : ViewModelBase
{
    private readonly Subject<Unit> _edited = new();
    private bool _syncing;
    private string? _simpleError;

    /// <summary>Raised when the user changes anything about the rule (not when derived values are refreshed).</summary>
    public IObservable<Unit> Edited => _edited;

    [Reactive] public partial string Name { get; set; } = "";
    [Reactive] public partial string Note { get; set; } = "";
    [Reactive] public partial bool Enabled { get; set; } = true;
    [Reactive] public partial bool Stop { get; set; } = true;

    /// <summary>The <c>when</c> block as YAML text.</summary>
    [Reactive] public partial string WhenYaml { get; set; } = "";

    // Simple fields: only usable while the YAML is in the simple shape (see IsWhenSimple)
    [Reactive] public partial string SimpleDescription { get; set; } = "";
    [Reactive] public partial string SimpleAmountLt { get; set; } = "";
    [Reactive] public partial string SimpleAmountGt { get; set; } = "";
    [Reactive] public partial string SimpleBank { get; set; } = "";

    /// <summary>False when the YAML is invalid or uses nesting/operators the simple fields cannot show.</summary>
    [Reactive] public partial bool IsWhenSimple { get; set; } = true;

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
        Watch(this.WhenAnyValue(x => x.WhenYaml), _ => SyncSimpleFieldsFromYaml());
        Watch(this.WhenAnyValue(x => x.SimpleDescription), _ => SyncYamlFromSimpleFields());
        Watch(this.WhenAnyValue(x => x.SimpleAmountLt), _ => SyncYamlFromSimpleFields());
        Watch(this.WhenAnyValue(x => x.SimpleAmountGt), _ => SyncYamlFromSimpleFields());
        Watch(this.WhenAnyValue(x => x.SimpleBank), _ => SyncYamlFromSimpleFields());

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
        item.WhenYaml = rule.When is AllCondition { Conditions.Count: 0 } ? "" : RuleYaml.SerializeCondition(rule.When);
        item.SyncSimpleFieldsFromCondition(rule.When);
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
        copy.WhenYaml = WhenYaml;
        copy.SimpleDescription = SimpleDescription;
        copy.SimpleAmountLt = SimpleAmountLt;
        copy.SimpleAmountGt = SimpleAmountGt;
        copy.SimpleBank = SimpleBank;
        copy.IsWhenSimple = IsWhenSimple;
        copy._simpleError = _simpleError;
        copy._syncing = false;
        foreach (var action in Actions) copy.Actions.Add(action.Clone());
        return copy;
    }

    // ---- when: simple fields <-> yaml ----

    private void SyncYamlFromSimpleFields()
    {
        var parts = new List<Condition>();
        _simpleError = null;

        if (SimpleDescription.Trim().Length > 0) parts.Add(new DescriptionCondition(SimpleDescription.Trim()));

        decimal? lt = null, gt = null;
        if (SimpleAmountLt.Trim().Length > 0 && !TryNumber(SimpleAmountLt, out lt))
            _simpleError = $"'{SimpleAmountLt.Trim()}' is not a number (amount less than)";
        if (SimpleAmountGt.Trim().Length > 0 && !TryNumber(SimpleAmountGt, out gt))
            _simpleError ??= $"'{SimpleAmountGt.Trim()}' is not a number (amount greater than)";
        if (lt is { } ltValue) parts.Add(new AmountLessThan(ltValue));
        if (gt is { } gtValue) parts.Add(new AmountGreaterThan(gtValue));

        if (SimpleBank.Trim().Length > 0) parts.Add(new BankCondition([SimpleBank.Trim()]));

        // A bad number leaves the YAML at its last good value; Build() reports the error so saving stays blocked
        if (_simpleError is not null) return;

        Condition condition = parts.Count switch
        {
            0 => new AllCondition([]),
            1 => parts[0],
            _ => new AllCondition(parts),
        };

        _syncing = true;
        try
        {
            WhenYaml = parts.Count == 0 ? "" : RuleYaml.SerializeCondition(condition);
            IsWhenSimple = true;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncSimpleFieldsFromYaml()
    {
        _simpleError = null;
        var (condition, errors) = RuleYaml.ParseCondition(WhenYaml);
        _syncing = true;
        try
        {
            if (condition is null || errors.Count > 0) IsWhenSimple = false;
            else SyncSimpleFieldsFromCondition(condition);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncSimpleFieldsFromCondition(Condition condition)
    {
        if (TryDecompose(condition) is not { } simple)
        {
            IsWhenSimple = false;
            return;
        }

        SimpleDescription = simple.Description;
        SimpleAmountLt = simple.Lt;
        SimpleAmountGt = simple.Gt;
        SimpleBank = simple.Bank;
        IsWhenSimple = true;
    }

    private static (string Description, string Lt, string Gt, string Bank)? TryDecompose(Condition condition)
    {
        var leaves = condition switch
        {
            AllCondition all => all.Conditions,
            _ => [condition],
        };

        string description = "", lt = "", gt = "", bank = "";
        var seen = new HashSet<string>();
        foreach (var leaf in leaves)
        {
            switch (leaf)
            {
                case DescriptionCondition d when seen.Add("description"):
                    description = d.Pattern;
                    break;
                case AmountLessThan a when seen.Add("lt"):
                    lt = a.Value.ToString(CultureInfo.InvariantCulture);
                    break;
                case AmountGreaterThan a when seen.Add("gt"):
                    gt = a.Value.ToString(CultureInfo.InvariantCulture);
                    break;
                case BankCondition { Banks.Count: 1 } b when seen.Add("bank"):
                    bank = b.Banks[0];
                    break;
                default:
                    return null;
            }
        }

        return (description, lt, gt, bank);
    }

    private static bool TryNumber(string text, out decimal? value)
    {
        var ok = decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed);
        value = ok ? parsed : null;
        return ok;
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

        if (_simpleError is not null) problems.Add(RuleProblem.Error(label, _simpleError));

        var (when, whenErrors) = RuleYaml.ParseCondition(WhenYaml);
        foreach (var error in whenErrors) problems.Add(RuleProblem.Error(label, $"when: {error}"));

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

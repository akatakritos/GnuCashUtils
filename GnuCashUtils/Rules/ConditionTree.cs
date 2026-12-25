using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using GnuCashUtils.Core;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Rules;

/// <summary>What a node produced: the condition (null when the form is incomplete) and why, when it is.</summary>
public sealed record NodeBuild(Condition? Condition, IReadOnlyList<string> Errors);

public sealed record OperatorChoice(string Key, string Label);

/// <summary>
/// One row of the condition tree editor: a leaf (field, operator, value) or a group (all / any / not).
/// Edits to a node or anything below it are reported through <see cref="Edited"/>.
/// </summary>
public abstract class ConditionNodeViewModel : ViewModelBase
{
    protected readonly Subject<Unit> EditedSubject = new();

    public IObservable<Unit> Edited => EditedSubject;

    public GroupNodeViewModel? Parent { get; internal set; }

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    protected ConditionNodeViewModel() => RemoveCommand = ReactiveCommand.Create(() => { Parent?.Remove(this); });

    /// <summary>Builds the condition. Also refreshes inline validation on leaves, using the known bank names.</summary>
    public abstract NodeBuild Build(IReadOnlyCollection<string> knownBanks);

    /// <summary>The nodes that represent <paramref name="condition"/> (one row per leaf).</summary>
    public static IEnumerable<ConditionNodeViewModel> From(Condition condition)
    {
        switch (condition)
        {
            case DescriptionCondition d:
                yield return LeafNodeViewModel.Create("description", "matches", d.Pattern);
                break;
            case AmountLessThan a:
                yield return LeafNodeViewModel.Create("amount", "lt", Num(a.Value));
                break;
            case AmountAtMost a:
                yield return LeafNodeViewModel.Create("amount", "lte", Num(a.Value));
                break;
            case AmountGreaterThan a:
                yield return LeafNodeViewModel.Create("amount", "gt", Num(a.Value));
                break;
            case AmountAtLeast a:
                yield return LeafNodeViewModel.Create("amount", "gte", Num(a.Value));
                break;
            case AmountEquals a:
                yield return LeafNodeViewModel.Create("amount", "eq", Num(a.Value));
                break;
            case AmountBetween a:
                yield return LeafNodeViewModel.Create("amount", "between", Num(a.Min), Num(a.Max));
                break;
            case BankCondition bank:
                yield return LeafNodeViewModel.Create("bank", "is", string.Join(", ", bank.Banks));
                break;
            case AllCondition all:
                yield return GroupNodeViewModel.Create("all", all.Conditions);
                break;
            case AnyCondition any:
                yield return GroupNodeViewModel.Create("any", any.Conditions);
                break;
            case NotCondition not:
                yield return GroupNodeViewModel.Create("not", [not.Inner]);
                break;
            default:
                throw new ArgumentException($"Unsupported condition {condition.GetType().Name}");
        }
    }

    internal static string Num(decimal d) => d.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A single test: description regex, an amount comparison, or a bank.</summary>
public partial class LeafNodeViewModel : ConditionNodeViewModel
{
    public static IReadOnlyList<string> Fields { get; } = ["description", "amount", "bank"];

    private static readonly IReadOnlyList<OperatorChoice> AmountOperators =
    [
        new("lt", "<"), new("lte", "≤"), new("gt", ">"), new("gte", "≥"), new("eq", "="), new("between", "between"),
    ];

    private bool _loading;

    [Reactive] public partial string Field { get; set; } = "description";
    [Reactive] public partial string Operator { get; set; } = "matches";

    /// <summary>The regex, the number, the lower bound of a between, or comma separated bank names.</summary>
    [Reactive] public partial string Value { get; set; } = "";

    /// <summary>The upper bound of a between.</summary>
    [Reactive] public partial string Value2 { get; set; } = "";

    /// <summary>Why this row is not valid yet (empty when it is).</summary>
    [Reactive] public partial string Error { get; set; } = "";

    /// <summary>
    /// The operator as shown by the amount operator picker: the same as <see cref="Operator"/> for an amount row, null
    /// otherwise. The picker's items never change, because swapping the items of a live ComboBox drops its selection.
    /// </summary>
    [Reactive] public partial string? AmountOperator { get; set; }

    [ObservableAsProperty] public partial bool IsAmount { get; }
    [ObservableAsProperty] public partial bool IsBetween { get; }

    /// <summary>Description and bank rows have a single operator, shown as text.</summary>
    [ObservableAsProperty] public partial string OperatorLabel { get; }

    public IReadOnlyList<string> FieldChoices => Fields;
    public IReadOnlyList<OperatorChoice> AmountOperatorChoices => AmountOperators;

    public LeafNodeViewModel()
    {
        _isAmountHelper = this.WhenAnyValue(x => x.Field).Select(f => f == "amount")
            .ToProperty(this, x => x.IsAmount);
        _isBetweenHelper = this.WhenAnyValue(x => x.Field, x => x.Operator, (f, o) => f == "amount" && o == "between")
            .ToProperty(this, x => x.IsBetween);
        _operatorLabelHelper = this.WhenAnyValue(x => x.Field).Select(f => f == "bank" ? "is" : "matches regex")
            .ToProperty(this, x => x.OperatorLabel, initialValue: "matches regex");

        // A different field means a different operator and a value that no longer makes sense
        this.WhenAnyValue(x => x.Field).Skip(1).Subscribe(field =>
        {
            if (_loading) return;
            Operator = DefaultOperator(field);
            Value = "";
            Value2 = "";
        });

        // The amount picker mirrors Operator (see AmountOperator); picking from it writes back. Nothing selected is ignored.
        this.WhenAnyValue(x => x.Field, x => x.Operator, (f, o) => f == "amount" ? o : null)
            .Subscribe(o => AmountOperator = o);
        this.WhenAnyValue(x => x.AmountOperator).Skip(1)
            .Where(o => o is not null && Field == "amount" && o != Operator)
            .Subscribe(o => Operator = o!);

        void Watch<T>(IObservable<T> source) => source.Skip(1).Subscribe(_ =>
        {
            if (!_loading) EditedSubject.OnNext(Unit.Default);
        });
        Watch(this.WhenAnyValue(x => x.Field));
        Watch(this.WhenAnyValue(x => x.Operator));
        Watch(this.WhenAnyValue(x => x.Value));
        Watch(this.WhenAnyValue(x => x.Value2));
    }

    public static LeafNodeViewModel Create(string field, string op, string value, string value2 = "")
    {
        var leaf = new LeafNodeViewModel { _loading = true };
        leaf.Field = field;
        leaf.Operator = op;
        leaf.Value = value;
        leaf.Value2 = value2;
        leaf._loading = false;
        return leaf;
    }

    private static string DefaultOperator(string field) => field switch
    {
        "amount" => "lt",
        "bank" => "is",
        _ => "matches",
    };

    public override NodeBuild Build(IReadOnlyCollection<string> knownBanks)
    {
        var errors = new List<string>();
        Condition? condition = null;

        switch (Field)
        {
            case "description":
                if (string.IsNullOrWhiteSpace(Value)) errors.Add("enter a regex to match the description against");
                else condition = new DescriptionCondition(Value);
                break;

            case "amount":
                condition = BuildAmount(errors);
                break;

            case "bank":
                var names = Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (names.Length == 0) errors.Add("enter a bank name (several can be separated by commas)");
                else condition = new BankCondition(names);
                break;

            default:
                errors.Add($"unknown field '{Field}'");
                break;
        }

        // What the rule validator would say, shown on the row itself
        var shown = new List<string>(errors);
        if (condition is Leaf leaf) shown.AddRange(leaf.Validate(knownBanks));
        Error = string.Join("; ", shown);

        return new NodeBuild(errors.Count == 0 ? condition : null, errors);
    }

    private Condition? BuildAmount(List<string> errors)
    {
        if (!TryNumber(Value, out var first))
        {
            errors.Add(Value.Trim().Length == 0 ? "enter an amount" : $"'{Value.Trim()}' is not a number");
            return null;
        }

        if (Operator == "between")
        {
            if (TryNumber(Value2, out var second)) return new AmountBetween(first, second);
            errors.Add(Value2.Trim().Length == 0 ? "enter the upper amount" : $"'{Value2.Trim()}' is not a number");
            return null;
        }

        return Operator switch
        {
            "lt" => new AmountLessThan(first),
            "lte" => new AmountAtMost(first),
            "gt" => new AmountGreaterThan(first),
            "gte" => new AmountAtLeast(first),
            "eq" => new AmountEquals(first),
            _ => Unknown(errors),
        };
    }

    private AmountCondition? Unknown(List<string> errors)
    {
        errors.Add($"unknown amount operator '{Operator}'");
        return null;
    }

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

/// <summary>A group of conditions: all of them, any of them, or none of them (not).</summary>
public partial class GroupNodeViewModel : ConditionNodeViewModel
{
    public static IReadOnlyList<string> Kinds { get; } = ["all", "any", "not"];

    private readonly Dictionary<ConditionNodeViewModel, IDisposable> _childSubscriptions = [];
    private bool _loading;

    /// <summary>"all", "any" or "not". A "not" over several children negates all of them together.</summary>
    [Reactive] public partial string Kind { get; set; } = "all";

    public ObservableCollection<ConditionNodeViewModel> Children { get; } = [];

    public IReadOnlyList<string> KindChoices => Kinds;

    public ReactiveCommand<Unit, Unit> AddConditionCommand { get; }
    public ReactiveCommand<Unit, Unit> AddAllCommand { get; }
    public ReactiveCommand<Unit, Unit> AddAnyCommand { get; }
    public ReactiveCommand<Unit, Unit> AddNotCommand { get; }

    public GroupNodeViewModel()
    {
        AddConditionCommand = ReactiveCommand.Create(() => { AddCondition(); });
        AddAllCommand = ReactiveCommand.Create(() => { AddGroup("all"); });
        AddAnyCommand = ReactiveCommand.Create(() => { AddGroup("any"); });
        AddNotCommand = ReactiveCommand.Create(() => { AddGroup("not"); });

        this.WhenAnyValue(x => x.Kind).Skip(1).Subscribe(_ =>
        {
            if (!_loading) EditedSubject.OnNext(Unit.Default);
        });

        Children.CollectionChanged += OnChildrenChanged;
    }

    public static GroupNodeViewModel Create(string kind, IEnumerable<Condition> children)
    {
        var group = new GroupNodeViewModel { _loading = true };
        group.Kind = kind;
        group.Load(children);
        group._loading = false;
        return group;
    }

    /// <summary>Replaces the children with the rows for <paramref name="conditions"/>.</summary>
    public void Load(IEnumerable<Condition> conditions)
    {
        Children.Clear();
        foreach (var node in conditions.SelectMany(From)) Children.Add(node);
    }

    public LeafNodeViewModel AddCondition()
    {
        var leaf = new LeafNodeViewModel();
        Children.Add(leaf);
        return leaf;
    }

    public GroupNodeViewModel AddGroup(string kind)
    {
        var group = new GroupNodeViewModel { Kind = kind };
        Children.Add(group);
        return group;
    }

    public void Remove(ConditionNodeViewModel child) => Children.Remove(child);

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var subscription in _childSubscriptions.Values) subscription.Dispose();
            _childSubscriptions.Clear();
        }

        foreach (ConditionNodeViewModel old in e.OldItems ?? Array.Empty<ConditionNodeViewModel>())
        {
            if (_childSubscriptions.Remove(old, out var subscription)) subscription.Dispose();
            old.Parent = null;
        }

        foreach (ConditionNodeViewModel added in e.NewItems ?? Array.Empty<ConditionNodeViewModel>())
        {
            added.Parent = this;
            _childSubscriptions[added] = added.Edited.Subscribe(_ => EditedSubject.OnNext(Unit.Default));
        }

        if (!_loading) EditedSubject.OnNext(Unit.Default);
    }

    public override NodeBuild Build(IReadOnlyCollection<string> knownBanks)
    {
        var (children, errors) = BuildChildren(knownBanks);
        if (errors.Count > 0) return new NodeBuild(null, errors);

        Condition condition = Kind switch
        {
            "any" => new AnyCondition(children),
            "not" => new NotCondition(children.Count == 1 ? children[0] : new AllCondition(children)),
            _ => new AllCondition(children),
        };
        return new NodeBuild(condition, []);
    }

    /// <summary>
    /// Builds the whole tree when this group is the root. The root is an implicit "all": no children is no conditions,
    /// one child is just that condition, and several are an all.
    /// </summary>
    public NodeBuild BuildRoot(IReadOnlyCollection<string> knownBanks)
    {
        var (children, errors) = BuildChildren(knownBanks);
        if (errors.Count > 0) return new NodeBuild(null, errors);

        return new NodeBuild(children.Count == 1 ? children[0] : new AllCondition(children), []);
    }

    private (List<Condition> Children, List<string> Errors) BuildChildren(IReadOnlyCollection<string> knownBanks)
    {
        var conditions = new List<Condition>();
        var errors = new List<string>();
        foreach (var child in Children)
        {
            var built = child.Build(knownBanks);
            if (built.Condition is not null) conditions.Add(built.Condition);
            errors.AddRange(built.Errors);
        }

        return (conditions, errors);
    }
}

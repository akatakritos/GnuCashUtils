using System;
using System.Reactive.Subjects;

namespace GnuCashUtils.Rules;

/// <summary>A new rule to start from, e.g. a categorization row the user wants a rule for.</summary>
public sealed record RuleDraft(string Description, string? Account);

/// <summary>
/// Hands a draft from wherever it was started (the categorization grid) to the rules editor, and tells the main
/// window to show the editor.
/// </summary>
public interface IRuleDraftService
{
    /// <summary>Raised after <see cref="Request"/>; subscribers should call <see cref="TakePending"/>.</summary>
    IObservable<RuleDraft> Drafts { get; }

    void Request(RuleDraft draft);

    /// <summary>The draft nobody has picked up yet (the editor may not exist when it is requested), or null.</summary>
    RuleDraft? TakePending();
}

public sealed class RuleDraftService : IRuleDraftService
{
    private readonly Subject<RuleDraft> _drafts = new();
    private RuleDraft? _pending;

    public IObservable<RuleDraft> Drafts => _drafts;

    public void Request(RuleDraft draft)
    {
        _pending = draft;
        _drafts.OnNext(draft);
    }

    public RuleDraft? TakePending()
    {
        var pending = _pending;
        _pending = null;
        return pending;
    }
}

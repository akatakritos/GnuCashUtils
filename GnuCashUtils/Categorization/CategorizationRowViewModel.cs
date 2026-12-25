using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using GnuCashUtils.BulkEdit;
using GnuCashUtils.Core;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace GnuCashUtils.Categorization;

public partial class CategorizationRowViewModel : ViewModelBase
{
    public DateOnly Date { get; init; }
    [Reactive] public partial string Description { get; set; }
    public decimal Amount { get; init; }
    [Reactive] public partial Account? SelectedAccount { get; set; }
    [Reactive] public partial double Confidence { get; set; }
    public string? IgnoredLabel { get; private set; }

    /// <summary>Row is left out of the saved CSV (set by a rule's <c>ignore</c> action).</summary>
    [Reactive] public partial bool IsIgnored { get; set; }

    /// <summary>Split memo from a rule's <c>set_memo</c> action; written to the Memo column.</summary>
    public string? Memo { get; private set; }

    /// <summary>Tags from rules' <c>add_tag</c> actions; written into the Notes column as #[tag].</summary>
    public IReadOnlyList<Tag> Tags { get; private set; } = [];
    public bool IsManuallyEdited { get; private set; }
    
    private readonly ObservableAsPropertyHelper<bool> _isValid;
    public bool IsValid => _isValid.Value;
    
    private readonly ObservableAsPropertyHelper<string> _statusIcon;
    public string StatusIcon => _statusIcon.Value;
    
    public int CsvIndex { get; }

    public CategorizationRowViewModel(DateOnly date, string description, decimal amount, int csvIndex = 0)
    {
        CsvIndex = csvIndex;
        Date = date;
        Description = description;
        Amount = amount;

        // An ignored row is not saved, so it needs no account
        _isValid = this.WhenAnyValue(x => x.SelectedAccount, x => x.IsIgnored,
                (account, ignored) => account is not null || ignored)
            .ToProperty(this, x => x.IsValid);

        _statusIcon = this.WhenAnyValue(x => x.IsValid, x => x.IsIgnored,
                (valid, ignored) => ignored ? "🚫" : valid ? "✅" : "❌")
            .ToProperty(this, x => x.StatusIcon);

        this.WhenAnyValue(x => x.Description)
            .Skip(1)
            .Subscribe(_ => { IsManuallyEdited = true; });

        this.WhenAnyValue(x => x.SelectedAccount)
            .Skip(1)
            .Subscribe(_ => { IsManuallyEdited = true; });
    }

    public void SetFromClassifier(Account? account, double confidence, string? ignoredLabel = null)
    {
        SelectedAccount = account;
        Confidence = confidence;
        IgnoredLabel = ignoredLabel;
        IsManuallyEdited = false;
    }

    /// <summary>Applies the memo, tags and ignore flag produced by rules.</summary>
    public void SetFromRules(string? memo, IEnumerable<Tag> tags, bool ignored)
    {
        Memo = memo;
        Tags = tags.ToList();
        IsIgnored = ignored;
    }
}

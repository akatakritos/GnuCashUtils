using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Utils;
using Avalonia.Input;

namespace GnuCashUtils.Core.Controls;

/// <summary>
/// An AutoCompleteBox for ':'-separated account names that highlights the best match while typing. Tab, Enter or a
/// click accepts the highlighted match. Escape closes the list without accepting it.
/// </summary>
public class AccountAutoCompleteBox : AutoCompleteBox
{
    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    protected override ISelectionAdapter? GetSelectionAdapterPart(INameScope nameScope)
    {
        var adapter = base.GetSelectionAdapterPart(nameScope);
        // Enter and mouse clicks. The base class only picks up selection *changes*, so it would miss a commit of the
        // item we already highlighted.
        if (adapter != null) adapter.Commit += (_, _) => AcceptHighlighted();
        return adapter;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        // DataGrid focuses a cell editor before its template is applied, when the base class has no text box to pass
        // the focus on to. Without this, typing does nothing until the box is clicked.
        if (IsFocused && e.NameScope.Find<TextBox>("PART_TextBox") is { } textBox)
        {
            textBox.Focus();
            textBox.SelectAll();
        }
    }

    protected override void OnPopulating(PopulatingEventArgs e)
    {
        // Otherwise refilling the list deselects the old highlight, which the base class treats as a user selection
        if (SelectionAdapter != null) SelectionAdapter.SelectedItem = null;
        base.OnPopulating(e);
    }

    /// <summary>Also called each time the list is refiltered while open.</summary>
    protected override void OnDropDownOpened(EventArgs e)
    {
        base.OnDropDownOpened(e);
        // Setting the adapter's SelectedItem only highlights: it doesn't change our SelectedItem or the typed text
        if (SelectionAdapter != null) SelectionAdapter.SelectedItem = FindBestMatch();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Tab && IsDropDownOpen)
        {
            AcceptHighlighted();
            SetCurrentValue(IsDropDownOpenProperty, false);
            // Not handled, so Tab still moves on to the next cell or control
        }

        base.OnKeyDown(e);
    }

    private void AcceptHighlighted()
    {
        if (SelectionAdapter?.SelectedItem is { } item) SetCurrentValue(SelectedItemProperty, item);
    }

    private object? FindBestMatch()
    {
        var search = SearchText;
        if (string.IsNullOrWhiteSpace(search)) return null;
        // MinBy keeps the first of equally good matches, i.e. the topmost in the list
        return SelectionAdapter?.ItemsSource?.Cast<object>().MinBy(item => Rank(search, FormatValue(item) ?? ""));
    }

    /// <summary>Lower is better.</summary>
    public static int Rank(string search, string fullName)
    {
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        var leaf = fullName[(fullName.LastIndexOf(':') + 1)..];

        if (fullName.Equals(search, ignoreCase)) return 0;
        if (leaf.Equals(search, ignoreCase)) return 1;
        if (leaf.StartsWith(search, ignoreCase)) return 2;
        if (fullName.StartsWith(search, ignoreCase) || fullName.Contains(":" + search, ignoreCase)) return 3;
        return leaf.Contains(search, ignoreCase) ? 4 : 5;
    }
}

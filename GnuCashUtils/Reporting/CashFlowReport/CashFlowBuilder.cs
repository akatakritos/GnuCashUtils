using System;
using System.Collections.Generic;
using System.Linq;
using GnuCashUtils.Reporting.Shared;

namespace GnuCashUtils.Reporting.CashFlowReport;

public enum CashFlowKind { Income, Expense, Asset, Liability }

/// <param name="Account">Full account name.</param>
/// <param name="Value">Sum of the account's split values in the period, as GnuCash stores them: debits positive, credits negative.</param>
public record AccountFlow(string Account, CashFlowKind Kind, decimal Value);

/// <param name="Kind">Picks the color: income, expense, savings, debt, hub or other.</param>
public record FlowNode(string Id, string Label, string Kind);
public record FlowLink(string Source, string Target, decimal Value);

public enum FlowGroup { Expenses, Savings, Debt, Other }

/// <summary>Money coming in from <see cref="Label"/>, or going out to it.</summary>
public record FlowEntry(string Label, string Kind, decimal Amount, FlowGroup? Group = null);

public class CashFlowData
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    public required IReadOnlyList<FlowNode> Nodes { get; init; }
    public required IReadOnlyList<FlowLink> Links { get; init; }
    /// <summary>Where the money came from, largest first.</summary>
    public required IReadOnlyList<FlowEntry> Sources { get; init; }
    /// <summary>Where it went, largest first.</summary>
    public required IReadOnlyList<FlowEntry> Destinations { get; init; }
    /// <summary>Total through the middle of the diagram.</summary>
    public required decimal MoneyIn { get; init; }
    public required decimal Income { get; init; }
    /// <summary>Spent, after refunds.</summary>
    public required decimal Expenses { get; init; }
    public decimal LeftOver => Income - Expenses;
    /// <summary>The part of income not spent, or null when there was no income.</summary>
    public decimal? SavingsRate => Income > 0 ? LeftOver / Income : null;
    public bool IsEmpty => Links.Count == 0;
}

/// <summary>
/// Lays out where money came from and where it went. Income accounts are the sources; expenses, increases in
/// asset accounts (savings and investments) and paying down debt are the destinations. Each account is netted over the
/// period, so an account that shrank is a source (money withdrawn) and one that grew is a destination.
/// </summary>
public static class CashFlowBuilder
{
    private const decimal Cent = 0.005m;
    public const string OtherLabel = "Other / unselected accounts";

    public static CashFlowData Build(IReadOnlyCollection<AccountFlow> flows, DateOnly from, DateOnly to, bool groupByCategory)
    {
        var sources = new List<FlowEntry>();
        var sinks = new List<FlowEntry>();
        decimal income = 0, expenses = 0;

        foreach (var kind in Enum.GetValues<CashFlowKind>())
        {
            var ofKind = flows.Where(f => f.Kind == kind).ToList();
            var labels = AccountNames.Labels(ofKind.Select(f => f.Account), groupByCategory);

            foreach (var group in ofKind.GroupBy(f => labels[f.Account]))
            {
                var sum = Math.Round(group.Sum(f => f.Value), 2);
                if (Math.Abs(sum) < Cent) continue;
                var label = group.Key;

                switch (kind)
                {
                    case CashFlowKind.Income:
                        income += -sum;
                        if (sum < 0) sources.Add(new FlowEntry(label, "income", -sum));
                        else sinks.Add(new FlowEntry($"{label} (net loss)", "expense", sum, FlowGroup.Expenses));
                        break;
                    case CashFlowKind.Expense:
                        expenses += sum;
                        if (sum > 0) sinks.Add(new FlowEntry(label, "expense", sum, FlowGroup.Expenses));
                        else sources.Add(new FlowEntry($"{label} (refunds)", "income", -sum));
                        break;
                    case CashFlowKind.Asset:
                        if (sum > 0) sinks.Add(new FlowEntry(label, "savings", sum, FlowGroup.Savings));
                        else sources.Add(new FlowEntry($"{label} (withdrawn)", "savings", -sum));
                        break;
                    case CashFlowKind.Liability:
                        // Debit on a liability pays it down; credit borrows
                        if (sum > 0) sinks.Add(new FlowEntry($"{label} (paid down)", "debt", sum, FlowGroup.Debt));
                        else sources.Add(new FlowEntry($"{label} (borrowed)", "debt", -sum));
                        break;
                }
            }
        }

        // Accounts left out of the selection (and things like opening balances) can leave the two sides unequal.
        // Show the gap rather than hide it, so the diagram always balances
        var gap = Math.Round(sources.Sum(s => s.Amount) - sinks.Sum(s => s.Amount), 2);
        if (gap >= Cent) sinks.Add(new FlowEntry(OtherLabel, "other", gap, FlowGroup.Other));
        else if (gap <= -Cent) sources.Add(new FlowEntry(OtherLabel, "other", -gap));

        sources = sources.OrderByDescending(s => s.Amount).ThenBy(s => s.Label, StringComparer.OrdinalIgnoreCase).ToList();
        sinks = sinks.OrderByDescending(s => s.Amount).ThenBy(s => s.Label, StringComparer.OrdinalIgnoreCase).ToList();

        var (nodes, links) = Layout(sources, sinks);

        return new CashFlowData
        {
            From = from,
            To = to,
            Nodes = nodes,
            Links = links,
            Sources = sources,
            Destinations = sinks,
            MoneyIn = sources.Sum(s => s.Amount),
            Income = income,
            Expenses = expenses,
        };
    }

    /// <summary>Sources, then one node for the money coming in, then expenses / savings / debt, then the accounts.</summary>
    private static (List<FlowNode>, List<FlowLink>) Layout(List<FlowEntry> sources, List<FlowEntry> sinks)
    {
        var nodes = new List<FlowNode>();
        var links = new List<FlowLink>();
        if (sources.Count == 0 && sinks.Count == 0) return (nodes, links);

        var hubLabel = sources.All(s => s.Kind == "income") ? "Income" : "Money in";
        nodes.Add(new FlowNode("hub", hubLabel, "hub"));

        for (var i = 0; i < sources.Count; i++)
        {
            nodes.Add(new FlowNode($"in{i}", sources[i].Label, sources[i].Kind));
            links.Add(new FlowLink($"in{i}", "hub", sources[i].Amount));
        }

        var groupTitles = new Dictionary<FlowGroup, (string Id, string Label, string Kind)>
        {
            [FlowGroup.Expenses] = ("grp-expenses", "Expenses", "expense"),
            [FlowGroup.Savings] = ("grp-savings", "Savings & investments", "savings"),
            [FlowGroup.Debt] = ("grp-debt", "Debt paydown", "debt"),
        };

        foreach (var (group, info) in groupTitles)
        {
            var members = sinks.Where(s => s.Group == group).ToList();
            if (members.Count == 0) continue;
            nodes.Add(new FlowNode(info.Id, info.Label, info.Kind));
            links.Add(new FlowLink("hub", info.Id, members.Sum(m => m.Amount)));
        }

        for (var i = 0; i < sinks.Count; i++)
        {
            var sink = sinks[i];
            nodes.Add(new FlowNode($"out{i}", sink.Label, sink.Kind));
            links.Add(new FlowLink(sink.Group is { } g && groupTitles.TryGetValue(g, out var info) ? info.Id : "hub", $"out{i}", sink.Amount));
        }

        return (nodes, links);
    }
}

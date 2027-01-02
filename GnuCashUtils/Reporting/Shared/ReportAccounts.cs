using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Reporting.Shared;

/// <param name="AccountType">GnuCash account type, e.g. EXPENSE, INCOME, BANK.</param>
public record ReportAccount(string Guid, string Name, string FullName, string AccountType);

/// <summary>The accounts of the given GnuCash types (placeholders excluded), ordered by full name.</summary>
public record FetchReportAccounts(IReadOnlyList<string> AccountTypes) : IRequest<List<ReportAccount>>;

public class FetchReportAccountsHandler(IDbConnectionFactory db) : IRequestHandler<FetchReportAccounts, List<ReportAccount>>
{
    public Task<List<ReportAccount>> Handle(FetchReportAccounts request, CancellationToken cancellationToken) =>
        Task.Run(() => Load(db, request.AccountTypes), cancellationToken);

    public static List<ReportAccount> Load(IDbConnectionFactory db, IReadOnlyCollection<string> accountTypes)
    {
        if (accountTypes.Count == 0) return [];

        using var connection = db.GetConnection();
        var rows = connection.Query<Row>(
            @"with recursive cte as (
                  select a.guid, a.name, a.name as full_name, a.account_type, a.placeholder
                  from accounts a join accounts p on a.parent_guid = p.guid and p.account_type = 'ROOT'
                  union all
                  select a.guid, a.name, cte.full_name || ':' || a.name, a.account_type, a.placeholder
                  from accounts a join cte on a.parent_guid = cte.guid)
              select guid, name, full_name, account_type
              from cte
              where account_type in @accountTypes and coalesce(placeholder, 0) = 0
              order by full_name", new { accountTypes });

        return rows.Select(r => new ReportAccount(r.Guid, r.Name, r.FullName, r.AccountType)).ToList();
    }

    private class Row
    {
        public string Guid { get; set; } = "";
        public string Name { get; set; } = "";
        public string FullName { get; set; } = "";
        public string AccountType { get; set; } = "";
    }
}

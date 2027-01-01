using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Nyl;

/// <summary>Account guid to the ticker of the non-currency commodity it holds.</summary>
public record FetchFundAccounts : IRequest<Dictionary<string, string>>;

public class FetchFundAccountsHandler(IDbConnectionFactory dbConnectionFactory)
    : IRequestHandler<FetchFundAccounts, Dictionary<string, string>>
{
    public Task<Dictionary<string, string>> Handle(FetchFundAccounts request, CancellationToken cancellationToken)
    {
        using var connection = dbConnectionFactory.GetConnection();
        var rows = connection.Query<(string Guid, string Mnemonic)>(
            """
            select a.guid as Guid, c.mnemonic as Mnemonic
            from accounts a
            join commodities c on c.guid = a.commodity_guid
            where c.namespace <> 'CURRENCY' and c.namespace <> 'template'
            """);
        return Task.FromResult(rows.ToDictionary(r => r.Guid, r => r.Mnemonic));
    }
}

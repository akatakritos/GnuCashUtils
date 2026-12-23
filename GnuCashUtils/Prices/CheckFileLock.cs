using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Prices;

/// <summary>
/// Throws <see cref="GnuCashFileLockedException"/> if GnuCash has the book open (it writes a row to
/// gnclock while the file is open).
/// </summary>
public record CheckFileLock : IRequest;

public class CheckFileLockHandler(IDbConnectionFactory dbConnectionFactory) : IRequestHandler<CheckFileLock>
{
    public Task Handle(CheckFileLock request, CancellationToken cancellationToken)
    {
        using var connection = dbConnectionFactory.GetConnection();
        if (connection.ExecuteScalar<long>("select count(*) from gnclock") > 0)
            throw new GnuCashFileLockedException();
        return Task.CompletedTask;
    }
}

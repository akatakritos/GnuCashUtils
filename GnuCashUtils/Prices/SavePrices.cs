using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using MediatR;
using Serilog;

namespace GnuCashUtils.Prices;

public record NewPrice(string CommodityGuid, string CurrencyGuid, DateOnly Date, decimal Value);

public record SavePrices(IReadOnlyList<NewPrice> Prices) : IRequest<SavePricesResult>;

public record SavePricesResult(int Inserted, int Skipped);

public class GnuCashFileLockedException()
    : Exception("GnuCash has this file open. Close it in GnuCash before saving prices.");

/// <summary>
/// Inserts prices into the GnuCash price database. A price is skipped if the commodity already has a
/// price in the same currency on that day, so running it repeatedly is harmless.
/// </summary>
public class SavePricesHandler(IDbConnectionFactory dbConnectionFactory) : IRequestHandler<SavePrices, SavePricesResult>
{
    /// <summary>
    /// GnuCash's source string for prices entered by a user (as opposed to "Finance::Quote").
    /// </summary>
    public const string PriceSource = "user:price";

    private static readonly ILogger _log = Log.ForContext<SavePricesHandler>();

    public Task<SavePricesResult> Handle(SavePrices request, CancellationToken cancellationToken)
    {
        using var connection = dbConnectionFactory.GetConnection();
        connection.Open();

        // BeginTransaction() is BEGIN IMMEDIATE (takes the write lock), so checking gnclock inside it
        // closes the window where GnuCash could open the file between the check and the inserts
        using var transaction = connection.BeginTransaction();
        if (connection.ExecuteScalar<long>("select count(*) from gnclock", transaction: transaction) > 0)
            throw new GnuCashFileLockedException();

        var inserted = 0;
        var skipped = 0;

        foreach (var price in request.Prices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (dayStart, dayEnd) = PriceFraction.LocalDayRange(price.Date);
            var exists = connection.ExecuteScalar<long>(
                """
                select count(*) from prices
                where commodity_guid = @CommodityGuid and currency_guid = @CurrencyGuid
                  and date >= @dayStart and date < @dayEnd
                """,
                new { price.CommodityGuid, price.CurrencyGuid, dayStart, dayEnd }, transaction) > 0;

            if (exists)
            {
                _log.Debug("Skipping {Commodity} on {Date}: price already exists", price.CommodityGuid, price.Date);
                skipped++;
                continue;
            }

            var (num, denom) = PriceFraction.FromDecimal(price.Value);
            connection.Execute(
                """
                insert into prices (guid, commodity_guid, currency_guid, date, source, type, value_num, value_denom)
                values (@guid, @CommodityGuid, @CurrencyGuid, @date, @source, 'last', @num, @denom)
                """,
                new
                {
                    guid = Guid.NewGuid().ToString("N"),
                    price.CommodityGuid,
                    price.CurrencyGuid,
                    date = PriceFraction.ToGnuCashDate(price.Date),
                    source = PriceSource,
                    num,
                    denom
                }, transaction);
            inserted++;
        }

        transaction.Commit();
        _log.Information("Saved {Inserted} prices, skipped {Skipped}", inserted, skipped);
        return Task.FromResult(new SavePricesResult(inserted, skipped));
    }
}

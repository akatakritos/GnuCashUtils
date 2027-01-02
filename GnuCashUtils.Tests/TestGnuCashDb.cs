using Dapper;
using GnuCashUtils.Core;
using Microsoft.Data.Sqlite;

namespace GnuCashUtils.Tests;

/// <summary>
/// A throwaway SQLite file with the subset of the GnuCash schema needed by handler tests.
/// Schemas are copied verbatim from a real GnuCash 5 sqlite book.
/// </summary>
public sealed class TestGnuCashDb : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gnucash-test-{Guid.NewGuid():N}.gnucash");
    public IDbConnectionFactory ConnectionFactory { get; }

    static TestGnuCashDb()
    {
        // Program.RegisterCoreServices sets this in the app
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public TestGnuCashDb()
    {
        using (var connection = Open())
        {
            connection.Execute(
                """
                CREATE TABLE commodities(guid text(32) PRIMARY KEY NOT NULL, namespace text(2048) NOT NULL, mnemonic text(2048) NOT NULL, fullname text(2048), cusip text(2048), fraction integer NOT NULL, quote_flag integer NOT NULL, quote_source text(2048), quote_tz text(2048));
                CREATE TABLE prices(guid text(32) PRIMARY KEY NOT NULL, commodity_guid text(32) NOT NULL, currency_guid text(32) NOT NULL, date text(19) NOT NULL, source text(2048), type text(2048), value_num bigint NOT NULL, value_denom bigint NOT NULL);
                CREATE TABLE accounts(guid text(32) PRIMARY KEY NOT NULL, name text(2048) NOT NULL, account_type text(2048) NOT NULL, commodity_guid text(32), commodity_scu integer NOT NULL, non_std_scu integer NOT NULL, parent_guid text(32), code text(2048), description text(2048), hidden integer, placeholder integer);
                CREATE TABLE splits(guid text(32) PRIMARY KEY NOT NULL, tx_guid text(32) NOT NULL, account_guid text(32) NOT NULL, memo text(2048) NOT NULL, action text(2048) NOT NULL, reconcile_state text(1) NOT NULL, reconcile_date text(19), value_num bigint NOT NULL, value_denom bigint NOT NULL, quantity_num bigint NOT NULL, quantity_denom bigint NOT NULL, lot_guid text(32));
                CREATE TABLE transactions(guid text(32) PRIMARY KEY NOT NULL, currency_guid text(32) NOT NULL, num text(2048) NOT NULL, post_date text(19), enter_date text(19), description text(2048));
                CREATE TABLE gnclock ( Hostname varchar(255), PID int );
                """);
        }

        ConnectionFactory = new SqliteConnectionFactory(Path);
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={Path};Pooling=False");
        connection.Open();
        return connection;
    }

    public TestGnuCashDb WithCommodity(string guid, string ns, string mnemonic, string? fullname = null, bool quoteFlag = true)
    {
        using var c = Open();
        c.Execute(
            "insert into commodities values (@guid, @ns, @mnemonic, @fullname, null, 1000, @quoteFlag, 'usa', '')",
            new { guid, ns, mnemonic, fullname, quoteFlag = quoteFlag ? 1 : 0 });
        return this;
    }

    public TestGnuCashDb WithAccount(string guid, string commodityGuid, string name = "acct",
        string accountType = "MUTUAL", string? parentGuid = null, bool placeholder = false)
    {
        using var c = Open();
        c.Execute(
            "insert into accounts values (@guid, @name, @accountType, @commodityGuid, 1000, 0, @parentGuid, '', '', 0, @placeholder)",
            new { guid, name, accountType, commodityGuid, parentGuid, placeholder = placeholder ? 1 : 0 });
        return this;
    }

    /// <summary>The ROOT account every other account hangs off. Reports that build full account names need it.</summary>
    public TestGnuCashDb WithRootAccount(string guid = "root") =>
        WithAccount(guid, "usd", "Root Account", "ROOT");

    /// <param name="postDate">As GnuCash stores it, e.g. "2026-03-05 10:59:00".</param>
    public TestGnuCashDb WithTransaction(string guid, string postDate, string description = "")
    {
        using var c = Open();
        c.Execute(
            "insert into transactions values (@guid, 'usd', '', @postDate, @postDate, @description)",
            new { guid, postDate, description });
        return this;
    }

    /// <summary>A split of a transaction with a money value (quantity is the same amount).</summary>
    public TestGnuCashDb WithValueSplit(string txGuid, string accountGuid, long valueNum, long valueDenom)
    {
        using var c = Open();
        c.Execute(
            "insert into splits values (@guid, @txGuid, @accountGuid, '', '', 'n', null, @valueNum, @valueDenom, @valueNum, @valueDenom, null)",
            new { guid = Guid.NewGuid().ToString("N"), txGuid, accountGuid, valueNum, valueDenom });
        return this;
    }

    public TestGnuCashDb WithSplit(string accountGuid, long quantityNum, long quantityDenom)
    {
        using var c = Open();
        c.Execute(
            "insert into splits values (@guid, 'tx', @accountGuid, '', '', 'n', null, 0, 1, @quantityNum, @quantityDenom, null)",
            new { guid = Guid.NewGuid().ToString("N"), accountGuid, quantityNum, quantityDenom });
        return this;
    }

    public TestGnuCashDb WithPrice(string commodityGuid, string currencyGuid, string date, long num, long denom,
        string source = "user:price-editor")
    {
        using var c = Open();
        c.Execute(
            "insert into prices values (@guid, @commodityGuid, @currencyGuid, @date, @source, 'last', @num, @denom)",
            new { guid = Guid.NewGuid().ToString("N"), commodityGuid, currencyGuid, date, source, num, denom });
        return this;
    }

    public TestGnuCashDb WithLock()
    {
        using var c = Open();
        c.Execute("insert into gnclock values ('somehost', 1234)");
        return this;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(Path); } catch (IOException) { /* best effort */ }
    }
}

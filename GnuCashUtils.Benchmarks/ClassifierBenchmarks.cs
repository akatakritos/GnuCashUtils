using BenchmarkDotNet.Attributes;
using Dapper;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Benchmarks;

/// <summary>
/// Benchmarks classifier training against a real GnuCash sqlite file.
/// Defaults to ~/Documents/gnucash/test.gnucash; override with GNUCASH_BENCH_DB.
/// The primary account defaults to "Liabilities:Discover Card"; override with GNUCASH_BENCH_ACCOUNT.
/// </summary>
[MemoryDiagnoser]
public class ClassifierBenchmarks
{
    private SqliteConnectionFactory _factory = null!;
    private AccountStore _accountStore = null!;
    private string _primaryAccountGuid = "";
    private List<(string Description, decimal Value, string Account)> _rows = [];

    [GlobalSetup]
    public void Setup()
    {
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

        var dbPath = Environment.GetEnvironmentVariable("GNUCASH_BENCH_DB")
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                         "Documents", "gnucash", "test.gnucash");
        if (!File.Exists(dbPath))
            throw new FileNotFoundException($"Benchmark database not found. Set GNUCASH_BENCH_DB. Tried: {dbPath}");

        _factory = new SqliteConnectionFactory();
        _factory.SetDatabase(dbPath);

        _accountStore = new AccountStore(new FetchAccountsMediator(new FetchAccounts(_factory)));
        _accountStore.Load().GetAwaiter().GetResult();

        var accountName = Environment.GetEnvironmentVariable("GNUCASH_BENCH_ACCOUNT") ?? "Liabilities:Discover Card";
        _primaryAccountGuid = _accountStore.Accounts.Items.First(a => a.FullName == accountName).Guid;

        // Pre-load rows so TrainOnly isolates the classifier from SQL/reader cost.
        using var conn = _factory.GetConnection();
        _rows = conn.Query<(string Description, string AccountGuid, int ValueNum, int ValueDenom)>(
                ClassifierBuilder.TrainingRowsSql, new { accountGuid = _primaryAccountGuid })
            .Select(r => (r.Description, r.ValueNum / (decimal)r.ValueDenom,
                _accountStore.Accounts.Lookup(r.AccountGuid).Value.FullName))
            .ToList();

        Console.WriteLine($"DB: {dbPath}  account: {accountName}  rows: {_rows.Count}");
    }

    /// <summary>The real code path: query + read loop + train.</summary>
    [Benchmark(Baseline = true)]
    public async Task<NaiveBayesianClassifier> FullBuild()
    {
        var builder = new ClassifierBuilder(_factory, _accountStore);
        return await builder.Build(_primaryAccountGuid, CancellationToken.None);
    }

    /// <summary>Only the SQL query and reading rows, no training.</summary>
    [Benchmark]
    public int QueryOnly()
    {
        using var conn = _factory.GetConnection();
        using var reader = conn.ExecuteReader(ClassifierBuilder.TrainingRowsSql,
            new { accountGuid = _primaryAccountGuid });
        var n = 0;
        while (reader.Read())
        {
            _ = Convert.ToString(reader["description"]);
            _ = Convert.ToString(reader["account_guid"]);
            _ = Convert.ToInt32(reader["value_num"]);
            _ = Convert.ToInt32(reader["value_denom"]);
            n++;
        }
        return n;
    }

    /// <summary>Only training on pre-loaded rows, no database.</summary>
    [Benchmark]
    public NaiveBayesianClassifier TrainOnly()
    {
        var classifier = new NaiveBayesianClassifier(new Tokenizer());
        foreach (var (description, value, account) in _rows)
            classifier.Train(description, value, account);
        return classifier;
    }

    /// <summary>Minimal IMediator that only knows how to fetch accounts.</summary>
    private class FetchAccountsMediator(FetchAccounts handler) : IMediator
    {
        public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            if (request is FetchAccountsRequest r)
                return (TResponse)(object)await handler.Handle(r, cancellationToken);
            throw new NotSupportedException(request.GetType().Name);
        }

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest => throw new NotSupportedException();
        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task Publish(object notification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification => throw new NotSupportedException();
    }
}

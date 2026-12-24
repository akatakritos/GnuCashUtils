using System;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;

namespace GnuCashUtils.Categorization;

public interface IClassifierBuilder
{
    IObservable<double> Progress { get; }
    IObservable<ClassifierBuilder.BuilderStatus> Status { get; }
    Task<NaiveBayesianClassifier> Build(string primaryAccountGuid, CancellationToken cancellationToken);
}
public class ClassifierBuilder: IClassifierBuilder
{
    public enum BuilderStatus
    {
        Idle,
        Running,
    }

    // Start from the primary account's splits (splits_account_guid_index) and fan out to the other splits of the
    // same transaction (splits_tx_guid_index). The previous "scan splits + exists subquery" form took ~3.4s.
    public const string TrainingRowsSql = @"
select t.description, o.account_guid, o.value_num, o.value_denom
from splits p
         join splits o on o.tx_guid = p.tx_guid and o.account_guid <> p.account_guid
         join transactions t on t.guid = p.tx_guid
where p.account_guid = @accountGuid";

    private readonly IDbConnectionFactory _dbConnectionFactory;
    private readonly IAccountStore _accountStore;

    private readonly BehaviorSubject<double> _progress = new(0);
    public IObservable<double> Progress => _progress;

    private readonly BehaviorSubject<BuilderStatus> _status = new(BuilderStatus.Idle);
    public IObservable<BuilderStatus> Status => _status;


    public ClassifierBuilder(IDbConnectionFactory dbConnectionFactory, IAccountStore accountStore)
    {
        _dbConnectionFactory = dbConnectionFactory;
        _accountStore = accountStore;
    }

    private void Cancel(CancellationToken cancellationToken)
    {
        _status.OnNext(BuilderStatus.Idle);
        cancellationToken.ThrowIfCancellationRequested();
    }

    public Task<NaiveBayesianClassifier> Build(string primaryAccountGuid, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            _status.OnNext(BuilderStatus.Running);
            using var conn = _dbConnectionFactory.GetConnection();
            var classifier = new NaiveBayesianClassifier(new Tokenizer());

            if (cancellationToken.IsCancellationRequested)
            {
                Cancel(cancellationToken);
            }

            var transactionCount =
                conn.ExecuteScalar<int>("select count(*) from splits where account_guid = @accountGuid",
                    new { accountGuid = primaryAccountGuid });

            _progress.OnNext(0);

            using var reader = conn.ExecuteReader(TrainingRowsSql, new { accountGuid = primaryAccountGuid });


            var processed = 0;
            while (reader.Read())
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    Cancel(cancellationToken);
                }
                var description = Convert.ToString(reader["description"])!;
                var accountGuid = Convert.ToString(reader["account_guid"])!;
                var numerator = Convert.ToInt32(reader["value_num"]);
                var denominator = Convert.ToInt32(reader["value_denom"]);
                var value = numerator / (decimal)denominator;

                classifier.Train(description!, value, _accountStore.Accounts.Lookup(accountGuid).Value.FullName);
                processed++;
                _progress.OnNext(processed / (double)transactionCount);

            }

            _status.OnNext(BuilderStatus.Idle);
            _progress.OnNext(1);
            return classifier;
        }, cancellationToken);
    }
}
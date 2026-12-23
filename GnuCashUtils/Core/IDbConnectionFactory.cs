using System;
using System.IO;
using System.Reactive.Subjects;
using Microsoft.Data.Sqlite;

namespace GnuCashUtils.Core;

public interface IDbConnectionFactory
{
    public SqliteConnection GetConnection();
    public void SetDatabase(string path);

    /// <summary>
    /// Emits the new path whenever <see cref="SetDatabase"/> switches to a different file, so
    /// screens holding data from the old book can reload. Does not replay the current path.
    /// </summary>
    public IObservable<string> DatabaseChanged { get; }
}

public class SqliteConnectionFactory : IDbConnectionFactory
{
    private string _connectionString = "";
    private string? _path;
    private readonly Subject<string> _databaseChanged = new();

    public IObservable<string> DatabaseChanged => _databaseChanged;

    public SqliteConnection GetConnection()
    {
        return new SqliteConnection(_connectionString);
    }

    public void SetDatabase(string path)
    {
        if (!File.Exists(path)) throw new Exception("Database file does not exist");
        _connectionString = $"Data Source={path}";

        var changed = _path != null && _path != path;
        _path = path;
        if (changed)
            _databaseChanged.OnNext(path);
    }
}

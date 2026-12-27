using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace GnuCashUtils.Core;

public interface IDbConnectionFactory
{
    public SqliteConnection GetConnection();
}

/// <summary>Opens connections to one GnuCash book. The book is fixed for the lifetime of the factory.</summary>
public class SqliteConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    /// <exception cref="FileNotFoundException">The book does not exist (SQLite would silently create an empty one).</exception>
    public SqliteConnectionFactory(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (!File.Exists(path)) throw new FileNotFoundException($"Database file does not exist: {path}", path);
        _connectionString = $"Data Source={path}";
    }

    public SqliteConnection GetConnection()
    {
        return new SqliteConnection(_connectionString);
    }
}

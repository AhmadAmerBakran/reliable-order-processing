using Microsoft.Data.Sqlite;

namespace OrderProcessing;

public sealed class Database
{
    private readonly string connectionString;

    public Database(string path, string role)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            DefaultTimeout = 5,
            Pooling = false
        }.ToString();

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;";
        command.ExecuteNonQuery();
        command.CommandText = role == "order" ? """
            CREATE TABLE IF NOT EXISTS Orders (Id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS Outbox (
                EventId TEXT PRIMARY KEY,
                OrderId TEXT NOT NULL,
                Sent INTEGER NOT NULL DEFAULT 0
            );
            """ : """
            CREATE TABLE IF NOT EXISTS Reservations (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OrderId TEXT NOT NULL,
                EventId TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ProcessedEvents (EventId TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS Deliveries (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OrderId TEXT NOT NULL,
                EventId TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    public static long Count(SqliteConnection connection, string sql, string id)
    {
        using var command = Command(connection, null, sql, ("$id", id));
        return Convert.ToInt64(command.ExecuteScalar());
    }
}

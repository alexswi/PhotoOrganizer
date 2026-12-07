using System.Globalization;
using Microsoft.Data.Sqlite;

namespace PhotoOrganizer.Core.Storage;

/// <summary>Small helpers over one SQLite connection, so the library code reads as queries rather than plumbing.</summary>
static class Db
{
    public static SqliteConnection Open(string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,            // so the file is released on Dispose (tests delete their temp folders)
            ForeignKeys = true,
        }.ToString());
        connection.Open();
        return connection;
    }

    public static SqliteCommand Command(this SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static int Execute(this SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] args)
    {
        using var cmd = c.Command(tx, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(this SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] args)
    {
        using var cmd = c.Command(tx, sql, args);
        var value = cmd.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static List<T> Query<T>(this SqliteConnection c, SqliteTransaction? tx, string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var cmd = c.Command(tx, sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    /// <summary>Capture times are stored as the camera's wall-clock time in a sortable text form, never converted.</summary>
    public const string CaptureTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff";

    public static string ToDb(DateTime captureTime) => captureTime.ToString(CaptureTimeFormat, CultureInfo.InvariantCulture);

    public static DateTime CaptureTimeFromDb(string text) =>
        DateTime.ParseExact(text, CaptureTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None);
}

using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace PhotoOrganizer.Core.Storage;

/// <summary>
/// Brings a library database up to date by applying the numbered schema steps in Storage/Migrations.
/// See Storage/Migrations/README.md for how to add one.
/// </summary>
static partial class Migrator
{
    const string ResourcePrefix = "PhotoOrganizer.Migrations.";

    /// <summary>A file name like <c>0002_01_sources_photos_copies_sessions.sql</c>: issue number, step within the issue, words.</summary>
    [GeneratedRegex(@"^(?<issue>\d{4})_(?<step>\d{2})_[a-z0-9_]+$")]
    private static partial Regex IdPattern();

    public sealed record Migration(string Id, string Sql);

    /// <summary>Every migration shipped in this assembly, in the order they are applied (issue, then step).</summary>
    public static IReadOnlyList<Migration> All()
    {
        var assembly = typeof(Migrator).Assembly;
        var list = new List<Migration>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            var id = Path.GetFileNameWithoutExtension(name[ResourcePrefix.Length..]);
            if (!IdPattern().IsMatch(id)) throw new InvalidOperationException($"Migration '{id}' is not named <issue:4 digits>_<step:2 digits>_<words>.sql");
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            list.Add(new Migration(id, reader.ReadToEnd()));
        }
        var duplicate = list.GroupBy(m => m.Id[..7]).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null) throw new InvalidOperationException($"Two migrations share issue and step {duplicate.Key}: {string.Join(", ", duplicate.Select(m => m.Id))}");
        return list.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Applies, each in its own transaction, every migration not yet recorded in schema_migrations.</summary>
    public static void Apply(SqliteConnection connection)
    {
        Execute(connection, null, "CREATE TABLE IF NOT EXISTS schema_migrations (id TEXT PRIMARY KEY, applied_at TEXT NOT NULL)");
        var applied = new HashSet<string>(StringComparer.Ordinal);
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id FROM schema_migrations";
            using var r = cmd.ExecuteReader();
            while (r.Read()) applied.Add(r.GetString(0));
        }
        foreach (var migration in All().Where(m => !applied.Contains(m.Id)))
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, migration.Sql);
            using var record = connection.CreateCommand();
            record.Transaction = tx;
            record.CommandText = "INSERT INTO schema_migrations (id, applied_at) VALUES ($id, $at)";
            record.Parameters.AddWithValue("$id", migration.Id);
            record.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
            record.ExecuteNonQuery();
            tx.Commit();
        }
    }

    static void Execute(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

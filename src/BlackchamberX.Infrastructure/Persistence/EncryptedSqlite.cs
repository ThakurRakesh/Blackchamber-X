using System.Data.Common;
using BlackchamberX.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BlackchamberX.Infrastructure.Persistence;

/// <summary>
/// Every Blackchamber-X SQLite database is a SQLCipher database: AES-256 page encryption with an
/// HMAC-SHA-512 per page. Each database gets its own 256-bit raw key derived from the master key,
/// so the file on disk is unreadable without it. A database created before encryption was added is
/// converted on first start (<see cref="EnsureEncrypted"/>).
/// </summary>
public static class EncryptedSqlite
{
    private static int _initialized;

    public static void Init()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 0) SQLitePCL.Batteries_V2.Init();
    }

    public static string KeyHex(StudioKeyRing keys, string databaseName)
        => Convert.ToHexString(keys.DeriveKey("sqlcipher:" + databaseName));

    /// <summary>Pooling is off so every physical connection receives the key before its first statement.</summary>
    public static string ConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = Path.GetFullPath(path),
        Pooling = false
    }.ToString();

    public static void ApplyKey(DbConnection connection, string keyHex)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA key = \"x'{keyHex}'\";";
        cmd.ExecuteNonQuery();
    }

    public static SqliteConnection Open(string path, string keyHex)
    {
        Init();
        var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        ApplyKey(c, keyHex);
        return c;
    }

    /// <summary>True when the file opens with the key (or does not exist yet).</summary>
    public static bool IsEncryptedWith(string path, string keyHex)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0) return true;
        try
        {
            using var c = Open(path, keyHex);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
            cmd.ExecuteScalar();
            return true;
        }
        catch (SqliteException) { return false; }
    }

    /// <summary>
    /// Converts a plain SQLite file to SQLCipher in place (sqlcipher_export into a new file, then
    /// swap). Returns true when a conversion happened. Throws if the file is neither plain nor ours.
    /// </summary>
    public static bool EnsureEncrypted(string path, string keyHex)
    {
        Init();
        if (IsEncryptedWith(path, keyHex)) return false;
        var full = Path.GetFullPath(path);
        var tmp = full + ".encrypting";
        if (File.Exists(tmp)) File.Delete(tmp);
        using (var plain = new SqliteConnection(ConnectionString(full)))
        {
            plain.Open();
            using var cmd = plain.CreateCommand();
            try
            {
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); SELECT count(*) FROM sqlite_master;";
                cmd.ExecuteScalar();
            }
            catch (SqliteException e)
            {
                throw new InvalidOperationException($"{Path.GetFileName(full)} can't be opened: it is encrypted with a different key. Restore the original master key (BCX_MASTER_KEY or the key file).", e);
            }
            cmd.CommandText = $"ATTACH DATABASE '{tmp.Replace("'", "''")}' AS encrypted KEY \"x'{keyHex}'\"; SELECT sqlcipher_export('encrypted'); DETACH DATABASE encrypted;";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        var backup = full + ".plain-backup";
        File.Move(full, backup, overwrite: true);
        File.Move(tmp, full);
        foreach (var side in new[] { "-wal", "-shm" }) if (File.Exists(full + side)) File.Delete(full + side);
        // the plain copy is overwritten before deletion so the old pages don't linger
        try
        {
            var len = new FileInfo(backup).Length;
            using (var fs = new FileStream(backup, FileMode.Open, FileAccess.Write))
            {
                var zeros = new byte[64 * 1024];
                for (long done = 0; done < len; done += zeros.Length) fs.Write(zeros, 0, (int)Math.Min(zeros.Length, len - done));
            }
            File.Delete(backup);
        }
        catch (IOException) { }
        return true;
    }
}

/// <summary>EF Core hook: sends the SQLCipher key on every connection the context opens.</summary>
public sealed class SqlCipherKeyInterceptor(string keyHex) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        => EncryptedSqlite.ApplyKey(connection, keyHex);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        EncryptedSqlite.ApplyKey(connection, keyHex);
        return Task.CompletedTask;
    }
}

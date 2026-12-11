using Microsoft.Data.Sqlite;
using NovaDM.Helpers;
using NovaDM.Models;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Text;

namespace NovaDM.Data;

public sealed class DownloadRepository
{
    private const string Columns =
        "id, url, file_name, save_dir, total_bytes, downloaded_bytes, status, supports_ranges, max_segments, " +
        "etag, last_modified, referer, cookie, user_agent, error_message, date_added, date_completed, " +
        "priority, scheduled_at";

    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public DownloadRepository(string? databasePath = null)
    {
        databasePath ??= Path.Combine(AppPaths.DataDirectory, "downloads.db");
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    public async Task InitializeAsync()
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS downloads (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                url TEXT NOT NULL,
                file_name TEXT NOT NULL,
                save_dir TEXT NOT NULL,
                total_bytes INTEGER NOT NULL DEFAULT -1,
                downloaded_bytes INTEGER NOT NULL DEFAULT 0,
                status INTEGER NOT NULL,
                supports_ranges INTEGER NOT NULL DEFAULT 0,
                max_segments INTEGER NOT NULL DEFAULT 8,
                etag TEXT,
                last_modified TEXT,
                referer TEXT,
                cookie TEXT,
                user_agent TEXT,
                error_message TEXT,
                date_added TEXT NOT NULL,
                date_completed TEXT,
                priority INTEGER NOT NULL DEFAULT 1,
                scheduled_at TEXT
            );
            CREATE TABLE IF NOT EXISTS segments (
                download_id INTEGER NOT NULL,
                idx INTEGER NOT NULL,
                start_byte INTEGER NOT NULL,
                end_byte INTEGER NOT NULL,
                downloaded_bytes INTEGER NOT NULL,
                PRIMARY KEY (download_id, idx)
            );
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT
            );
            """;
        await cmd.ExecuteNonQueryAsync();

        // Existing databases predate priority/scheduled_at; add them in place so nobody loses their list.
        await EnsureColumnAsync(conn, "downloads", "priority", "INTEGER NOT NULL DEFAULT 1");
        await EnsureColumnAsync(conn, "downloads", "scheduled_at", "TEXT");
    }

    /// <summary>Adds a column when it is missing. SQLite has no "ADD COLUMN IF NOT EXISTS".</summary>
    private static async Task EnsureColumnAsync(SqliteConnection conn, string table, string column, string definition)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var info = conn.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info({table})";
            await using var reader = await info.ExecuteReaderAsync();
            while (await reader.ReadAsync()) existing.Add(reader.GetString(1));
        }

        if (existing.Contains(column)) return;

        await using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        await alter.ExecuteNonQueryAsync();
    }

    public async Task<List<DownloadItem>> LoadAllAsync()
    {
        var items = new List<DownloadItem>();
        await using var conn = await OpenAsync();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Columns} FROM downloads ORDER BY id";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) items.Add(ReadItem(reader));
        }

        var byId = items.ToDictionary(i => i.Id);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "SELECT download_id, idx, start_byte, end_byte, downloaded_bytes FROM segments ORDER BY download_id, idx";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                if (!byId.TryGetValue(reader.GetInt64(0), out var item)) continue;
                var segment = new DownloadSegment
                {
                    Index = reader.GetInt32(1),
                    StartByte = reader.GetInt64(2),
                    EndByte = reader.GetInt64(3)
                };
                segment.SetDownloaded(reader.GetInt64(4));
                item.Segments.Add(segment);
            }
        }
        return items;
    }

    public async Task<long> InsertAsync(DownloadItem item)
    {
        await _writeLock.WaitAsync();
        try
        {
            await using var conn = await OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO downloads (url, file_name, save_dir, total_bytes, downloaded_bytes, status, supports_ranges,
                    max_segments, etag, last_modified, referer, cookie, user_agent, error_message, date_added, date_completed,
                    priority, scheduled_at)
                VALUES ($url, $file_name, $save_dir, $total, $downloaded, $status, $ranges,
                    $max_segments, $etag, $last_modified, $referer, $cookie, $user_agent, $error, $date_added, $date_completed,
                    $priority, $scheduled_at);
                SELECT last_insert_rowid();
                """;
            BindItem(cmd, item);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }
        finally { _writeLock.Release(); }
    }

    /// <summary>Saves the item row and replaces its segment rows in one transaction.</summary>
    public async Task SaveAsync(DownloadItem item, CancellationToken ct = default)
    {
        var segments = item.Segments.ToArray();
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenAsync(ct);
            using var tx = conn.BeginTransaction();

            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE downloads SET url=$url, file_name=$file_name, save_dir=$save_dir, total_bytes=$total,
                        downloaded_bytes=$downloaded, status=$status, supports_ranges=$ranges, max_segments=$max_segments,
                        etag=$etag, last_modified=$last_modified, referer=$referer, cookie=$cookie, user_agent=$user_agent,
                        error_message=$error, date_added=$date_added, date_completed=$date_completed,
                        priority=$priority, scheduled_at=$scheduled_at
                    WHERE id=$id;
                    """;
                BindItem(cmd, item);
                cmd.Parameters.AddWithValue("$id", item.Id);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM segments WHERE download_id=$id";
                del.Parameters.AddWithValue("$id", item.Id);
                await del.ExecuteNonQueryAsync(ct);
            }

            if (segments.Length > 0)
            {
                await using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO segments (download_id, idx, start_byte, end_byte, downloaded_bytes) VALUES ($d, $i, $s, $e, $b)";
                ins.Parameters.AddWithValue("$d", item.Id);
                var pIdx = ins.Parameters.Add("$i", SqliteType.Integer);
                var pStart = ins.Parameters.Add("$s", SqliteType.Integer);
                var pEnd = ins.Parameters.Add("$e", SqliteType.Integer);
                var pDone = ins.Parameters.Add("$b", SqliteType.Integer);
                foreach (var s in segments)
                {
                    pIdx.Value = s.Index;
                    pStart.Value = s.StartByte;
                    pEnd.Value = s.EndByte;
                    pDone.Value = s.DownloadedBytes;
                    await ins.ExecuteNonQueryAsync(ct);
                }
            }
            tx.Commit();
        }
        finally { _writeLock.Release(); }
    }

    public async Task DeleteAsync(long id)
    {
        await _writeLock.WaitAsync();
        try
        {
            await using var conn = await OpenAsync();
            using var tx = conn.BeginTransaction();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM segments WHERE download_id=$id; DELETE FROM downloads WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync();
            tx.Commit();
        }
        finally { _writeLock.Release(); }
    }

    public async Task<string?> GetSettingAsync(string key)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        var result = await cmd.ExecuteScalarAsync();
        return result is null or DBNull ? null : Convert.ToString(result, CultureInfo.InvariantCulture);
    }

    public async Task SetSettingAsync(string key, string value)
    {
        await _writeLock.WaitAsync();
        try
        {
            await using var conn = await OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            await cmd.ExecuteNonQueryAsync();
        }
        finally { _writeLock.Release(); }
    }

    // ---------- helpers ----------
    private static object Db(string? value) => value is null ? DBNull.Value : value;

    private static void BindItem(SqliteCommand c, DownloadItem i)
    {
        c.Parameters.AddWithValue("$url", i.Url);
        c.Parameters.AddWithValue("$file_name", i.FileName);
        c.Parameters.AddWithValue("$save_dir", i.SaveDirectory);
        c.Parameters.AddWithValue("$total", i.TotalBytes);
        c.Parameters.AddWithValue("$downloaded", i.DownloadedBytes);
        c.Parameters.AddWithValue("$status", (int)i.Status);
        c.Parameters.AddWithValue("$ranges", i.SupportsRanges ? 1 : 0);
        c.Parameters.AddWithValue("$max_segments", i.MaxSegments);
        c.Parameters.AddWithValue("$etag", Db(i.ETag));
        c.Parameters.AddWithValue("$last_modified", Db(i.LastModified));
        c.Parameters.AddWithValue("$referer", Db(i.Referer));
        c.Parameters.AddWithValue("$cookie", Db(i.Cookie));
        c.Parameters.AddWithValue("$user_agent", Db(i.UserAgent));
        c.Parameters.AddWithValue("$error", Db(i.ErrorMessage));
        c.Parameters.AddWithValue("$date_added", i.DateAdded.ToString("o", CultureInfo.InvariantCulture));
        c.Parameters.AddWithValue("$date_completed", Db(i.DateCompleted?.ToString("o", CultureInfo.InvariantCulture)));
        c.Parameters.AddWithValue("$priority", i.Priority);
        c.Parameters.AddWithValue("$scheduled_at", Db(i.ScheduledAt?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)));
    }

    private static string? Str(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static DateTime ParseDate(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DownloadItem ReadItem(DbDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Url = r.GetString(1),
        FileName = r.GetString(2),
        SaveDirectory = r.GetString(3),
        TotalBytes = r.GetInt64(4),
        DownloadedBytes = r.GetInt64(5),
        Status = (DownloadStatus)r.GetInt32(6),
        SupportsRanges = r.GetInt32(7) != 0,
        MaxSegments = r.GetInt32(8),
        ETag = Str(r, 9),
        LastModified = Str(r, 10),
        Referer = Str(r, 11),
        Cookie = Str(r, 12),
        UserAgent = Str(r, 13),
        ErrorMessage = Str(r, 14),
        DateAdded = ParseDate(r.GetString(15)),
        DateCompleted = r.IsDBNull(16) ? null : ParseDate(r.GetString(16)),
        Priority = r.GetInt32(17),
        ScheduledAt = r.IsDBNull(18) ? null : ParseDate(r.GetString(18))
    };
}
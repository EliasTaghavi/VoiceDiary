using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

/// <summary>
/// ایندکس قابل‌بازسازی خاطرات: متن + FTS5 برای جستجوی کلیدواژه‌ای،
/// و بردارهای embedding (به‌صورت BLOB) برای جستجوی معنایی.
/// منبع اصلی داده همیشه فایل‌های .md است.
/// </summary>
public class DiaryIndexService
{
    private const int MaxChunkChars = 1200;
    private const double MinSemanticScore = 0.30; // آستانه شباهت معنایی؛ در صورت نیاز تنظیم شود
    private const int RrfK = 60;

    private sealed record CachedChunk(long EntryId, float[] Vector);

    private readonly OllamaService _ollama;
    private readonly string _dbPath;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly object _cacheLock = new();
    private List<CachedChunk>? _cache;
    private string? _cacheModel;
    private bool _initialized;
    private bool _hasFts;

    public string? LastError { get; private set; }

    public DiaryIndexService(OllamaService ollama)
    {
        _ollama = ollama;
        _dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDiary", "index.db");
    }

    public static string KeyOf(DiaryEntry entry) => Path.GetFileNameWithoutExtension(entry.WavPath);

    // ───────────────────────── ایندکس‌کردن ─────────────────────────

    public async Task<bool> SyncAsync(
        IReadOnlyList<DiaryEntry> entries, IProgress<(int Done, int Total)>? progress = null,
        CancellationToken ct = default)
    {
        LastError = null;
        if (!EnsureInitialized()) return false;

        await _writer.WaitAsync(ct);
        try { RemoveMissing(entries.Where(e => File.Exists(e.MdPath)).Select(KeyOf).ToHashSet()); }
        finally { _writer.Release(); }

        var done = 0;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!await IndexEntryAsync(entry, ct)) return false;
            progress?.Report((++done, entries.Count));
        }

        return true;
    }

    public async Task<bool> IndexEntryAsync(DiaryEntry entry, CancellationToken ct = default)
    {
        await _writer.WaitAsync(ct);
        try { return await IndexCoreAsync(entry, ct); }
        finally { _writer.Release(); }
    }

    private async Task<bool> IndexCoreAsync(DiaryEntry entry, CancellationToken ct)
    {
        LastError = null;
        if (!EnsureInitialized()) return false;
        if (!File.Exists(entry.MdPath)) return true; // چیزی برای ایندکس نیست

        var content = TextNormalizer.ToPlainText(await File.ReadAllTextAsync(entry.MdPath, ct));
        if (string.IsNullOrWhiteSpace(content)) return true;

        var key = KeyOf(entry);
        var model = AppSettings.EmbeddingModelName;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

        if (IsUpToDate(key, hash, model)) return true;

        var chunks = Chunk(content);
        var vectors = new List<float[]>();
        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();
            var vector = await _ollama.EmbedAsync(chunk, ct);
            if (vector is null)
            {
                LastError = _ollama.LastError;
                return false;
            }
            vectors.Add(vector);
        }

        try
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();

            long entryId;
            var existing = Scalar(conn, tx, "SELECT id FROM entries WHERE entry_key=$k", ("$k", key));
            if (existing is long existingId)
            {
                entryId = existingId;
                Exec(conn, tx, "DELETE FROM chunks WHERE entry_id=$id", ("$id", entryId));
                if (_hasFts) Exec(conn, tx, "DELETE FROM entries_fts WHERE rowid=$id", ("$id", entryId));
                Exec(conn, tx,
                    "UPDATE entries SET timestamp=$t, content=$c, content_hash=$h, embedding_model=$m WHERE id=$id",
                    ("$t", entry.Timestamp.ToString("s", CultureInfo.InvariantCulture)),
                    ("$c", content), ("$h", hash), ("$m", model), ("$id", entryId));
            }
            else
            {
                Exec(conn, tx,
                    "INSERT INTO entries(entry_key, timestamp, content, content_hash, embedding_model) " +
                    "VALUES ($k, $t, $c, $h, $m)",
                    ("$k", key), ("$t", entry.Timestamp.ToString("s", CultureInfo.InvariantCulture)),
                    ("$c", content), ("$h", hash), ("$m", model));
                entryId = (long)Scalar(conn, tx, "SELECT last_insert_rowid()")!;
            }

            if (_hasFts)
                Exec(conn, tx, "INSERT INTO entries_fts(rowid, content) VALUES ($id, $c)",
                    ("$id", entryId), ("$c", TextNormalizer.NormalizeForSearch(content)));

            for (var i = 0; i < chunks.Count; i++)
                Exec(conn, tx,
                    "INSERT INTO chunks(entry_id, chunk_index, text, embedding) VALUES ($e, $i, $t, $b)",
                    ("$e", entryId), ("$i", i), ("$t", chunks[i]), ("$b", ToBytes(vectors[i])));

            tx.Commit();
        }
        catch (SqliteException ex)
        {
            LastError = $"{UiLanguage.Get("IndexWrite")}{ex.Message}";
            return false;
        }

        InvalidateCache();
        return true;
    }

    // ───────────────────────── جستجو ─────────────────────────

    public async Task<List<SearchHit>> SearchAsync(string query, int topK, CancellationToken ct = default)
    {
        LastError = null;
        if (!EnsureInitialized()) return new List<SearchHit>();

        var model = AppSettings.EmbeddingModelName;
        var queryVector = await _ollama.EmbedAsync(TextNormalizer.ToPlainText(query), ct);
        if (queryVector is null)
            LastError = "جستجوی معنایی در دسترس نیست؛ فقط بر اساس کلیدواژه جستجو شد.\n" + _ollama.LastError;

        return await Task.Run(() =>
        {
            var semanticRank = queryVector is null ? new List<long>() : RankSemantic(queryVector, model);
            var keywordRank = RankKeyword(query, 30);

            // ادغام دو رتبه‌بندی با Reciprocal Rank Fusion
            var fused = new Dictionary<long, double>();
            void AddRanking(List<long> ranking)
            {
                for (var i = 0; i < ranking.Count; i++)
                    fused[ranking[i]] = fused.GetValueOrDefault(ranking[i]) + 1.0 / (RrfK + i + 1);
            }
            AddRanking(semanticRank);
            AddRanking(keywordRank);

            var top = fused.OrderByDescending(kv => kv.Value).Take(topK).ToList();
            return LoadHits(top);
        }, ct);
    }

    private List<long> RankSemantic(float[] query, string model)
    {
        var best = new Dictionary<long, double>();

        foreach (var chunk in GetCache(model))
        {
            if (chunk.Vector.Length != query.Length) continue;

            var score = Cosine(query, chunk.Vector);
            if (score < MinSemanticScore) continue;

            if (!best.TryGetValue(chunk.EntryId, out var current) || score > current)
                best[chunk.EntryId] = score;
        }

        return best.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
    }

    private List<long> RankKeyword(string query, int limit)
    {
        var result = new List<long>();
        if (!_hasFts) return result;

        var tokens = TextNormalizer.Tokenize(query);
        if (tokens.Count == 0) return result;

        var match = string.Join(" OR ", tokens.Select(t => $"\"{t}\""));

        try
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT rowid FROM entries_fts WHERE entries_fts MATCH $q ORDER BY bm25(entries_fts) LIMIT $n";
            cmd.Parameters.AddWithValue("$q", match);
            cmd.Parameters.AddWithValue("$n", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read()) result.Add(reader.GetInt64(0));
        }
        catch (SqliteException)
        {
            // پرس‌وجوی نامعتبر FTS: فقط از رتبه‌بندی معنایی استفاده می‌شود
        }

        return result;
    }

    private List<SearchHit> LoadHits(List<KeyValuePair<long, double>> top)
    {
        var hits = new List<SearchHit>();
        if (top.Count == 0) return hits;

        using var conn = Open();
        using var cmd = conn.CreateCommand();

        var names = top.Select((_, i) => $"$p{i}").ToList();
        cmd.CommandText =
            $"SELECT id, entry_key, timestamp, content FROM entries WHERE id IN ({string.Join(",", names)})";
        for (var i = 0; i < top.Count; i++)
            cmd.Parameters.AddWithValue(names[i], top[i].Key);

        var rows = new Dictionary<long, (string Key, DateTime Timestamp, string Content)>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
                rows[reader.GetInt64(0)] = (
                    reader.GetString(1),
                    DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                    reader.GetString(3));
        }

        foreach (var (id, score) in top.Select(kv => (kv.Key, kv.Value)))
            if (rows.TryGetValue(id, out var row))
                hits.Add(new SearchHit(row.Key, row.Timestamp, row.Content, score));

        return hits;
    }

    // ───────────────────────── کش بردارها ─────────────────────────

    private List<CachedChunk> GetCache(string model)
    {
        lock (_cacheLock)
        {
            if (_cache is not null && _cacheModel == model) return _cache;
        }

        var list = new List<CachedChunk>();
        using (var conn = Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "SELECT c.entry_id, c.embedding FROM chunks c JOIN entries e ON e.id = c.entry_id " +
                "WHERE e.embedding_model = $m";
            cmd.Parameters.AddWithValue("$m", model);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var bytes = reader.GetFieldValue<byte[]>(1);
                var vector = new float[bytes.Length / sizeof(float)];
                Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
                list.Add(new CachedChunk(reader.GetInt64(0), vector));
            }
        }

        lock (_cacheLock)
        {
            _cache = list;
            _cacheModel = model;
        }
        return list;
    }

    private void InvalidateCache()
    {
        lock (_cacheLock) { _cache = null; }
    }

    // ───────────────────────── دیتابیس ─────────────────────────

    private readonly object _initLock = new();

    private bool EnsureInitialized()
    {
        lock (_initLock) return InitializeCore();
    }

    private bool InitializeCore()
    {
        if (_initialized) return true;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);

            using var conn = Open();
            Exec(conn, null, "PRAGMA journal_mode=WAL");
            Exec(conn, null,
                "CREATE TABLE IF NOT EXISTS entries (" +
                "id INTEGER PRIMARY KEY, entry_key TEXT NOT NULL UNIQUE, timestamp TEXT NOT NULL, " +
                "content TEXT NOT NULL, content_hash TEXT NOT NULL, embedding_model TEXT NOT NULL)");
            Exec(conn, null,
                "CREATE TABLE IF NOT EXISTS chunks (" +
                "id INTEGER PRIMARY KEY, entry_id INTEGER NOT NULL, chunk_index INTEGER NOT NULL, " +
                "text TEXT NOT NULL, embedding BLOB NOT NULL)");
            Exec(conn, null, "CREATE INDEX IF NOT EXISTS idx_chunks_entry ON chunks(entry_id)");

            try
            {
                Exec(conn, null,
                    "CREATE VIRTUAL TABLE IF NOT EXISTS entries_fts USING fts5(content, " +
                    "tokenize='unicode61 remove_diacritics 2')");
                _hasFts = true;
            }
            catch (SqliteException)
            {
                _hasFts = false; // بدون FTS5 فقط جستجوی معنایی کار می‌کند
            }

            _initialized = true;
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"{UiLanguage.Get("IndexOpen")}{ex.Message}";
            return false;
        }
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        return conn;
    }

    private bool IsUpToDate(string key, string hash, string model)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT content_hash, embedding_model FROM entries WHERE entry_key=$k";
        cmd.Parameters.AddWithValue("$k", key);

        using var reader = cmd.ExecuteReader();
        return reader.Read() && reader.GetString(0) == hash && reader.GetString(1) == model;
    }

    private void RemoveMissing(HashSet<string> liveKeys)
    {
        using var conn = Open();

        var stale = new List<long>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, entry_key FROM entries";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (!liveKeys.Contains(reader.GetString(1)))
                    stale.Add(reader.GetInt64(0));
        }

        if (stale.Count == 0) return;

        using var tx = conn.BeginTransaction();
        foreach (var id in stale)
        {
            Exec(conn, tx, "DELETE FROM chunks WHERE entry_id=$id", ("$id", id));
            if (_hasFts) Exec(conn, tx, "DELETE FROM entries_fts WHERE rowid=$id", ("$id", id));
            Exec(conn, tx, "DELETE FROM entries WHERE id=$id", ("$id", id));
        }
        tx.Commit();

        InvalidateCache();
    }

    private static void Exec(
        SqliteConnection conn, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(
        SqliteConnection conn, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd.ExecuteScalar();
    }

    // ───────────────────────── ابزارها ─────────────────────────

    private static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB) + 1e-12);
    }

    /// <summary>متن را به تکه‌های حداکثر ~۱۲۰۰ کاراکتری (بر اساس پاراگراف/جمله) می‌شکند.</summary>
    private static List<string> Chunk(string text)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();

        void Flush()
        {
            if (current.Length == 0) return;
            chunks.Add(current.ToString());
            current.Clear();
        }

        var separators = new[] { '.', '؟', '!', '؛', '?' };

        foreach (var paragraph in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = paragraph;

            while (p.Length > MaxChunkChars)
            {
                var cut = p.LastIndexOfAny(separators, MaxChunkChars - 1);
                if (cut < MaxChunkChars / 2) cut = MaxChunkChars - 1;

                Flush();
                chunks.Add(p[..(cut + 1)].Trim());
                p = p[(cut + 1)..].Trim();
            }

            if (p.Length == 0) continue;
            if (current.Length + p.Length + 1 > MaxChunkChars) Flush();
            if (current.Length > 0) current.Append('\n');
            current.Append(p);
        }

        Flush();
        return chunks.Count > 0 ? chunks : new List<string> { text };
    }
}

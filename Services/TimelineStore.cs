using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public sealed record MemoryCard(string Key, string Title, string Preview, string Weather, bool Favorite,
    string Duration, string Tags, DiaryEntry Entry)
{
    public string DisplayTitle => Title == "خاطرهٔ صوتی" && Preview.Length == 0 && Tags.Length == 0 ? UiLanguage.Get("AudioTitle") : Title;
    public string Date => PersianDate.Format(Entry.Timestamp);
}

public sealed partial class TimelineStore
{
    public static readonly TimelineStore Shared = new(null,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDiary", "timeline.db"));
    private readonly string? _folder;
    private readonly string _connection;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> _paths = new();
    private string FolderFor(string key) => _paths.GetValueOrDefault(key) ?? _folder ?? AppSettings.Folder;
    private readonly Lazy<Task> _ready;
    public TimelineStore(string? folder, string path)
    {
        _folder = folder;
        _connection = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        _ready = new(() => Task.Run(() => { Directory.CreateDirectory(Path.GetDirectoryName(path)!); Import(); }));
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    public DiaryEntry Entry(string key) => new()
    {
        Timestamp = DateTime.ParseExact(key, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
        WavPath = Path.Combine(FolderFor(key), key + ".wav"),
        TxtPath = Path.Combine(FolderFor(key), key + ".wav.txt"),
        MdPath = Path.Combine(FolderFor(key), key + ".md")
    };

    private void Import()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS trash(id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS waves(id TEXT PRIMARY KEY, peaks BLOB);
            CREATE TABLE IF NOT EXISTS memories(
              id TEXT PRIMARY KEY, stamp TEXT, title TEXT, preview TEXT, duration TEXT,
              weather TEXT DEFAULT '', favorite INTEGER DEFAULT 0, tags TEXT);
            CREATE INDEX IF NOT EXISTS favorites ON memories(favorite,id);
            CREATE TABLE IF NOT EXISTS transcripts(id TEXT PRIMARY KEY, raw TEXT, markdown TEXT);
            """;
        cmd.ExecuteNonQuery();
        var folders = _folder == null ? AppSettings.AllFolders : new[] { _folder };
        using var tx = db.BeginTransaction();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,stamp FROM memories";
        var old = new Dictionary<string,string>();
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) old[rows.GetString(0)] = rows.GetString(1);
        foreach (var folder in folders.Where(Directory.Exists))
        foreach (var path in Directory.EnumerateFiles(folder, "*.wav"))
        {
            var key = Path.GetFileNameWithoutExtension(path);
            if (!DateTime.TryParseExact(key,"yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None,out _)) continue;
            if (!_paths.TryAdd(key,folder)) continue;
            old.Remove(key, out var stamp);
            try { Save(db, tx, key, stamp, null); }
            catch (IOException) { /* Retry inaccessible files on the next synchronization. */ }
            catch (UnauthorizedAccessException) { }
        }
        if (folders.All(Directory.Exists))
        foreach (var key in old.Keys)
        {
            cmd.CommandText = "DELETE FROM memories WHERE id=$id; DELETE FROM transcripts WHERE id=$id; DELETE FROM trash WHERE id=$id; DELETE FROM waves WHERE id=$id";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$id",key);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static string Stamp(DiaryEntry entry) => string.Join("/", new[]{entry.WavPath,entry.TxtPath,entry.MdPath}.Select(p => File.GetLastWriteTimeUtc(p).Ticks));

    private void Save(SqliteConnection db, SqliteTransaction tx, string key, string? previous, string? weather)
    {
        var entry = Entry(key);
        var stamp = Stamp(entry);
        if (previous == stamp) return;
        var raw = entry.HasTxt ? File.ReadAllText(entry.TxtPath) : "";
        var md = entry.HasMd ? File.ReadAllText(entry.MdPath) : "";
        var lines = TextNormalizer.ToPlainText(string.IsNullOrWhiteSpace(md) ? raw : md)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var first = lines.FirstOrDefault() ?? "خاطرهٔ صوتی";
        var title = first.Length > 48 ? first[..48] + "…" : first;
        var preview = string.Join(" ", lines.Skip(first.Length > 48 ? 0 : 1));
        var tags = string.Join("  ", TextNormalizer.Tokenize( string.Join(" ",lines)).GroupBy(x=>x)
            .OrderByDescending(g=>g.Count()).Take(3).Select(g=>"#"+g.Key));
        var duration = AudioDuration(entry.WavPath);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM waves WHERE id=$id;
            INSERT INTO memories(id,stamp,title,preview,duration,weather,tags)
            VALUES($id,$stamp,$title,$preview,$duration,coalesce($weather,''),$tags)
            ON CONFLICT(id) DO UPDATE SET stamp=$stamp,title=$title,preview=$preview,duration=$duration,
              weather=coalesce($weather,weather),tags=$tags;
            INSERT OR REPLACE INTO transcripts VALUES($id,$raw,$md);
            """;
        cmd.Parameters.AddWithValue("$id",key);
        cmd.Parameters.AddWithValue("$stamp",stamp);
        cmd.Parameters.AddWithValue("$title",title);
        cmd.Parameters.AddWithValue("$preview",preview[..Math.Min(220,preview.Length)]);
        cmd.Parameters.AddWithValue("$duration",$"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}");
        cmd.Parameters.AddWithValue("$weather",(object?)weather ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tags",tags);
        cmd.Parameters.AddWithValue("$raw",raw);
        cmd.Parameters.AddWithValue("$md",md);
        cmd.ExecuteNonQuery();
    }

    internal static TimeSpan AudioDuration(string path) => WaveInfo.Read(path).Duration;

    public async Task UpdateAsync(string path, string? weather)
    {
        await _ready.Value;
        await Task.Run(() => {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var key = Path.GetFileNameWithoutExtension(path);
            _paths[key] = Path.GetDirectoryName(path)!;
            Save(db,tx,key,null,weather);
            tx.Commit();
        });
    }

    public async Task<List<MemoryCard>> PageAsync(int count, string before = ":", bool favorites = false,
        string from = "", string filter = "", bool trash = false)
    {
        await _ready.Value;
        return await Task.Run(() => {
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT id,title,preview,weather,favorite,duration,tags FROM memories WHERE id<$end AND id>=$start "
                + (trash ? "AND id IN (SELECT id FROM trash) " : "AND id NOT IN (SELECT id FROM trash) ")
                + (favorites ? "AND favorite=1 " : "")
                + (filter.Length > 0 ? "AND instr(title||preview||tags,$q)>0 " : "")
                + "ORDER BY id DESC LIMIT $n";
            cmd.Parameters.AddWithValue("$end",before);
            cmd.Parameters.AddWithValue("$start",from);
            cmd.Parameters.AddWithValue("$n",count);
            if (filter.Length>0) cmd.Parameters.AddWithValue("$q",filter);
            using var rows = cmd.ExecuteReader();
            var result = new List<MemoryCard>();
            while(rows.Read()) result.Add(new(rows.GetString(0),rows.GetString(1),rows.GetString(2),
                rows.GetString(3),rows.GetBoolean(4),rows.GetString(5),rows.GetString(6),Entry(rows.GetString(0))));
            return result;
        });
    }

    public async Task FavoriteAsync(string key)
    {
        await _ready.Value;
        await Task.Run(() => {
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE memories SET favorite=1-favorite WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",key);
            cmd.ExecuteNonQuery();
        });
    }
}

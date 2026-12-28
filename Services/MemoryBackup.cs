using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public sealed partial class TimelineStore
{
    private sealed record BackupItem(string Key, string Title, string Preview, string Tags,
        string Weather, bool Favorite, bool Trashed, Dictionary<string,string> Files);
    private sealed record BackupManifest(int Version, List<BackupItem> Memories);
    private static readonly string[] BackupExtensions = [".wav.txt", ".md", ".wav.queue", ".wav"];
    private const int ManifestLimit = 32 * 1024 * 1024;

    private static bool ValidKey(string key) => DateTime.TryParseExact(key, "yyyyMMdd_HHmmss",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string CopyChecked(Stream source, Stream destination, long limit, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int n;
        while ((n = source.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            limit -= n;
            if (limit < 0) throw new InvalidDataException();
            hash.AppendData(buffer, 0, n);
            destination.Write(buffer, 0, n);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static long SizeLimit(string extension) => extension switch
    {
        ".wav" => (long)uint.MaxValue + 8,
        ".wav.queue" => 8,
        _ => 64 * 1024 * 1024
    };

    internal async Task<int> BackupAsync(string destination, CancellationToken token)
    {
        await _ready.Value;
        return await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT id,title,preview,tags,weather,favorite,id IN (SELECT id FROM trash),stamp
                FROM memories ORDER BY id
                """;
            var rows = new List<(BackupItem Item, string Stamp, string Folder)>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    var key = reader.GetString(0);
                    if (!ValidKey(key) || !_paths.TryGetValue(key, out var folder))
                        throw new IOException(UiLanguage.Get("BackupUnavailable"));
                    rows.Add((new BackupItem(key, reader.GetString(1), reader.GetString(2),
                        reader.GetString(3), reader.GetString(4), reader.GetBoolean(5),
                        reader.GetBoolean(6), new()), reader.GetString(7), folder));
                }
            }
            if (rows.Count == 0) return 0;
            var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        foreach (var (item, stamp, folder) in rows)
                        {
                            token.ThrowIfCancellationRequested();
                            var entry = Entry(item.Key);
                            if (Stamp(entry) != stamp)
                                throw new IOException(UiLanguage.Get("BackupChanged"));
                            if (AudioDuration(entry.WavPath) <= TimeSpan.Zero)
                                throw new IOException(UiLanguage.Get("BackupAudio") + " " + item.Key);
                            foreach (var ext in BackupExtensions)
                            {
                                var name = item.Key + ext;
                                var path = Path.Combine(folder, name);
                                if (ext != ".wav" && !File.Exists(path)) continue;
                                using var input = File.OpenRead(path);
                                using var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                                item.Files.Add(ext, CopyChecked(input, output, SizeLimit(ext), token));
                            }
                            if (Stamp(entry) != stamp)
                                throw new IOException(UiLanguage.Get("BackupChanged"));
                        }
                        var manifest = new BackupManifest(1, rows.Select(x => x.Item).ToList());
                        var data = JsonSerializer.SerializeToUtf8Bytes(manifest);
                        if (data.Length > ManifestLimit) throw new InvalidDataException();
                        using (var info = zip.CreateEntry("voicediary.json").Open()) info.Write(data);
                        using var checksum = zip.CreateEntry("voicediary.sha256").Open();
                        checksum.Write(SHA256.HashData(data));
                    }
                    file.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp, destination, overwrite: false);
                return rows.Count;
            }
            finally { File.Delete(temp); }
        }, token);
    }

    private static BackupManifest ReadManifest(ZipArchive zip)
    {
        var info = zip.GetEntry("voicediary.json") ?? throw new InvalidDataException();
        if (info.Length > ManifestLimit) throw new InvalidDataException();
        using var stream = info.Open();
        using var data = new MemoryStream();
        CopyChecked(stream, data, ManifestLimit, CancellationToken.None);
        var checksum = zip.GetEntry("voicediary.sha256") ?? throw new InvalidDataException();
        if (checksum.Length != 32) throw new InvalidDataException();
        using var expected = checksum.Open();
        var digestBytes = new byte[32];
        expected.ReadExactly(digestBytes);
        var bytes = data.ToArray();
        if (!SHA256.HashData(bytes).SequenceEqual(digestBytes)) throw new InvalidDataException();
        var manifest = JsonSerializer.Deserialize<BackupManifest>(bytes);
        if (manifest is not { Version: 1, Memories.Count: > 0 }) throw new InvalidDataException();
        var keys = new HashSet<string>();
        foreach (var item in manifest.Memories)
        {
            if (item == null || !ValidKey(item.Key) || !keys.Add(item.Key) ||
                item.Files == null || !item.Files.ContainsKey(".wav") || item.Title == null ||
                item.Tags == null || item.Preview == null || item.Weather == null)
                throw new InvalidDataException();
            foreach (var (ext, digest) in item.Files)
            {
                if (!BackupExtensions.Contains(ext) || digest?.Length != 64 ||
                    zip.GetEntry(item.Key + ext) is not { } part || part.Length > SizeLimit(ext))
                    throw new InvalidDataException();
            }
        }
        return manifest;
    }

    internal async Task<(int Added, int Skipped)> RestoreAsync(string archive, string target,
        string[] folders, CancellationToken token)
    {
        await _ready.Value;
        return await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(archive);
            var manifest = ReadManifest(zip);
            Directory.CreateDirectory(target);
            var stage = Path.Combine(target, ".restore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                using var db = Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "SELECT id FROM memories";
                var existing = new HashSet<string>();
                using (var reader = cmd.ExecuteReader())
                    while (reader.Read()) existing.Add(reader.GetString(0));

                bool Conflict(string key) => existing.Contains(key) || _paths.ContainsKey(key) ||
                    folders.Any(folder => Directory.Exists(Path.Combine(folder, ".voicediary-pending", key)) ||
                        BackupExtensions.Any(ext => File.Exists(Path.Combine(folder, key + ext))));

                var missing = manifest.Memories.Where(item => !Conflict(item.Key)).ToList();
                // Only write known filenames constructed from validated IDs. Verify every
                // new entry before publishing any file to the live archive.
                foreach (var item in missing)
                {
                    foreach (var (ext, digest) in item.Files)
                    {
                        token.ThrowIfCancellationRequested();
                        var name = item.Key + ext;
                        using var input = zip.GetEntry(name)!.Open();
                        using var output = new FileStream(Path.Combine(stage, name), FileMode.CreateNew);
                        if (CopyChecked(input, output, zip.GetEntry(name)!.Length, token) != digest)
                            throw new InvalidDataException();
                        output.Flush(true);
                    }
                    if (AudioDuration(Path.Combine(stage, item.Key + ".wav")) <= TimeSpan.Zero)
                        throw new InvalidDataException();
                    if (item.Files.ContainsKey(".wav.queue") &&
                        File.ReadAllText(Path.Combine(stage, item.Key + ".wav.queue")) is not ("en" or "fa" or "auto"))
                        throw new InvalidDataException();
                }
                token.ThrowIfCancellationRequested();
                var moved = new List<string>();
                var added = new List<string>();
                using var tx = db.BeginTransaction();
                cmd.Transaction = tx;
                try
                {
                    foreach (var item in missing)
                    {
                        token.ThrowIfCancellationRequested();
                        if (Conflict(item.Key)) continue;
                        foreach (var ext in BackupExtensions.Where(item.Files.ContainsKey))
                        {
                            var name = item.Key + ext;
                            var final = Path.Combine(target, name);
                            File.Move(Path.Combine(stage, name), final, overwrite: false);
                            moved.Add(final);
                        }
                        if (!_paths.TryAdd(item.Key, target)) throw new IOException(UiLanguage.Get("Conflict"));
                        added.Add(item.Key);
                        Save(db, tx, item.Key, null, item.Weather);
                        cmd.CommandText = """
                            UPDATE memories SET title=$title,preview=$preview,tags=$tags,favorite=$favorite WHERE id=$id;
                            INSERT OR IGNORE INTO trash SELECT $id WHERE $trash=1;
                            """;
                        cmd.Parameters.Clear();
                        cmd.Parameters.AddWithValue("$id", item.Key);
                        cmd.Parameters.AddWithValue("$title", item.Title);
                        cmd.Parameters.AddWithValue("$preview", item.Preview);
                        cmd.Parameters.AddWithValue("$tags", item.Tags);
                        cmd.Parameters.AddWithValue("$favorite", item.Favorite);
                        cmd.Parameters.AddWithValue("$trash", item.Trashed);
                        cmd.ExecuteNonQuery();
                    }
                    token.ThrowIfCancellationRequested();
                    tx.Commit();
                }
                catch
                {
                    foreach (var key in added) _paths.TryRemove(key, out _);
                    foreach (var path in moved.AsEnumerable().Reverse())
                    {
                        try { File.Delete(path); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            System.Diagnostics.Debug.WriteLine(ex.Message);
                        }
                    }
                    throw;
                }
                return (added.Count, manifest.Memories.Count - added.Count);
            }
            finally { Directory.Delete(stage, recursive: true); }
        }, token);
    }
}

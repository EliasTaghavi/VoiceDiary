using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace VoiceDiary.Services;

// Each part is mono, signed little-endian PCM. A crash
// cannot leave a stale WAV header on the input to recovery.
internal sealed class RecordingSession : IDisposable
{
    private readonly FileStream _lease;
    private readonly string _directory;
    private readonly string _target;
    private int _next;
    public int SampleRate { get; private set; }
    public int BytesPerSample { get; private set; } = 2;
    public bool Enhance { get; private set; }
    private string RatePath => Path.Combine(_directory, "rate.txt");

    private RecordingSession(string directory)
    {
        _directory = directory;
        _target = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(directory)!)!,
            Path.GetFileName(directory) + ".wav");
        _lease = File.Open(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    private static string Root(string folder) => Path.Combine(folder, ".voicediary-pending");

    public static RecordingSession Create(string folder, IEnumerable<string> folders)
    {
        Directory.CreateDirectory(Root(folder));
        for (var time = DateTime.Now; ; time = time.AddSeconds(1))
        {
            var key = time.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            if (folders.Any(f => Directory.Exists(Path.Combine(Root(f), key)) ||
                File.Exists(Path.Combine(f, key + ".wav")) || File.Exists(Path.Combine(f, key + ".md")) ||
                File.Exists(Path.Combine(f, key + ".wav.txt")))) continue;
            var directory = Path.Combine(Root(folder), key);
            Directory.CreateDirectory(directory);
            var session = new RecordingSession(directory);
            if (!session.Parts().Any() && !File.Exists(session._target))
            {
                try
                {
                    session.SampleRate = AppSettings.Options.SampleRate;
                    session.BytesPerSample = session.SampleRate == 48000 ? 3 : 2;
                    session.Enhance = AppSettings.Options.EnhanceVoice;
                    File.WriteAllText(session.RatePath, session.BytesPerSample == 3 ? "48000:24" :
                        session.SampleRate.ToString(CultureInfo.InvariantCulture));
                    return session;
                }
                catch { session.Dispose(); throw; }
            }
            session.Dispose();
        }
    }

    public string NextPart() => Path.Combine(_directory, $"{_next++:D8}.pcm");
    private IEnumerable<FileInfo> Parts() => new DirectoryInfo(_directory).EnumerateFiles("*.pcm")
        .Where(f => f.Name.Length == 12 && f.Name[..8].All(char.IsAsciiDigit))
        .OrderBy(f => f.Name, StringComparer.Ordinal);

    public static IEnumerable<string> Pending(string[] folders)
    {
        foreach (var folder in folders)
        {
            if (!Directory.Exists(Root(folder))) continue;
            foreach (var path in Directory.GetDirectories(Root(folder)))
            {
                if (!DateTime.TryParseExact(Path.GetFileName(path), "yyyyMMdd_HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
                if (Directory.EnumerateFiles(path, "*.pcm").Any() &&
                    !File.Exists(Path.Combine(folder, Path.GetFileName(path) + ".wav"))) yield return path;
            }
        }
    }

    public static string Recover(string path)
    {
        using var session = new RecordingSession(path);
        // Sessions created before quality selection always used 16 kHz.
        var format = File.Exists(session.RatePath) ? File.ReadAllText(session.RatePath) : "16000";
        (session.SampleRate, session.BytesPerSample) = format switch
        {
            "48000:24" => (48000, 3), "48000" => (48000, 2),
            "32000" => (32000, 2), "16000" => (16000, 2),
            _ => throw new InvalidDataException(UiLanguage.Get("InvalidRate"))
        };
        return session.Publish();
    }

    public string Publish()
    {
        var parts = Parts().Where(f => f.Length >= BytesPerSample).ToArray();
        long bytes = parts.Sum(f => f.Length - f.Length % BytesPerSample);
        if (bytes == 0) throw new InvalidDataException(UiLanguage.Get("NoSamples"));
        var padding = bytes & 1;
        if (bytes + padding > uint.MaxValue - 36) throw new IOException(UiLanguage.Get("WavLimit"));

        var staging = Path.Combine(_directory, "output.tmp");
        using (var stream = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write("RIFF"u8);
            writer.Write((uint)(36 + bytes + padding));
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * BytesPerSample);
            writer.Write((ushort)BytesPerSample);
            writer.Write((ushort)(BytesPerSample * 8));
            writer.Write("data"u8);
            writer.Write((uint)bytes);
            foreach (var part in parts)
            {
                using var input = part.OpenRead();
                input.CopyTo(stream);
                if (input.Length != part.Length) throw new IOException(UiLanguage.Get("PartChanged"));
                var trailing = input.Length % BytesPerSample;
                if (trailing != 0)
                {
                    stream.SetLength(stream.Length - trailing);
                    stream.Position = stream.Length;
                }
            }
            if (stream.Length != 44 + bytes) throw new IOException(UiLanguage.Get("PartChanged"));
            if (padding != 0) writer.Write((byte)0);
            stream.Flush(true);
        }
        File.Move(staging, _target, overwrite: false);
        Cleanup();
        return _target;
    }

    public void DiscardIfEmpty()
    {
        try { if (!Parts().Any(f => f.Length > 0)) Cleanup(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void Cleanup()
    {
        try
        {
            foreach (var part in Parts().ToArray()) part.Delete();
            File.Delete(RatePath);
            Dispose();
            File.Delete(Path.Combine(_directory, "session.lock"));
            Directory.Delete(_directory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose() => _lease.Dispose();
}

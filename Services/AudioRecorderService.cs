using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public class AudioRecorderService
{
    private static readonly string[] CommonFfmpegPaths =
    {
        "/opt/homebrew/bin/ffmpeg",   // Homebrew on Apple Silicon
        "/usr/local/bin/ffmpeg",      // Homebrew on Intel Mac
        "/usr/bin/ffmpeg",            // Linux
        "ffmpeg",                     // fallback: امید به PATH
    };

    public volatile float Level;
    private Process? _ffmpeg;
    private string? _currentPath;
    private string? _sessionPath;
    private readonly List<string> _segments = new();
    private readonly System.Text.StringBuilder _log = new();

    private readonly string? _directory;
    public string RecordingsDirectory => _directory ?? AppSettings.Folder;
    public string? LastError { get; private set; }

    public AudioRecorderService(string? recordingsDirectory = null)
    {
        _directory = recordingsDirectory;
    }

    public bool StartRecording(out string? errorMessage)
    {
        errorMessage = null;
        LastError = null;
        if (_ffmpeg is not null) return false;
        _log.Clear();

        if (_sessionPath is null)
        {
            try { Directory.CreateDirectory(RecordingsDirectory); }
            catch (Exception ex) { errorMessage = ex.Message; return false; }
            var timestamp = DateTime.Now;
            do
            {
                _sessionPath = Path.Combine(RecordingsDirectory, $"{timestamp:yyyyMMdd_HHmmss}.wav");
                timestamp = timestamp.AddSeconds(1);
            } while (File.Exists(_sessionPath) || (_directory == null && AppSettings.AllFolders.Any(dir => File.Exists(Path.Combine(dir,Path.GetFileName(_sessionPath))))));
        }
        _currentPath = Path.Combine(Path.GetTempPath(), $"voicediary-{Guid.NewGuid():N}.wav");

        var ffmpegPath = ResolveFfmpegPath();
        if (ffmpegPath is null)
        {
            errorMessage = "ffmpeg پیدا نشد. با «brew install ffmpeg» نصبش کن.";
            LastError = errorMessage;
            return false;
        }

        try
        {
            _ffmpeg = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = BuildFfmpegArgs(_currentPath).Replace("-ar 16000", "-af astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.Peak_level -ar 16000"),
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            };

            _ffmpeg.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not string line) return;
                if (line.Contains("Peak_level="))
                {
                    float.TryParse(line[(line.LastIndexOf('=') + 1)..], System.Globalization.CultureInfo.InvariantCulture, out var db);
                    Level = line.EndsWith("-inf") ? 0 : Math.Clamp((db + 60) / 60, 0, 1);
                }
                else if (!line.Contains("Parsed_ametadata") && _log.Length < 8192) _log.AppendLine(line);
            };

            _ffmpeg.Start();
            _ffmpeg.BeginErrorReadLine();
            return true;
        }
        catch (Win32Exception ex)
        {
            errorMessage = $"اجرای ffmpeg شکست خورد: {ex.Message}";
            LastError = errorMessage;
            return false;
        }
    }

    private async Task<string?> StopSegmentAsync()
    {
        if (_ffmpeg is null) return null;

        try
        {
            await _ffmpeg.StandardInput.WriteAsync("q");
            _ffmpeg.StandardInput.Flush();
        }
        catch { /* اگر پردازش زودتر بسته شده باشد */ }

        await _ffmpeg.WaitForExitAsync();

        var path = _currentPath;
        var exitCode = _ffmpeg.ExitCode;
        _ffmpeg.Dispose();
        _ffmpeg = null;

        if (path is not null && (!File.Exists(path) || new FileInfo(path).Length < 100))
        {
            // فایل خالی/ساخته‌نشده یعنی ضبط واقعی انجام نشده — لاگ ffmpeg رو نگه می‌داریم
            LastError = _log.Length > 0 ? _log.ToString() : $"exit code: {exitCode}";
            return null;
        }

        return path;
    }

    public async Task<bool> PauseRecordingAsync()
    {
        var path = await StopSegmentAsync();
        if (path is null) return false;
        _segments.Add(path);
        return true;
    }

    public async Task<string?> StopRecordingAsync()
    {
        try
        {
            if (_ffmpeg is not null && !await PauseRecordingAsync()) return null;
            if (_segments.Count == 0 || _sessionPath is null) return null;

            if (_segments.Count == 1)
            {
                File.Copy(_segments[0], _sessionPath, overwrite: false);
            }
            else
            {
                // All segments have the same PCM format. The concat filter excludes paused time.
                var psi = new ProcessStartInfo(ResolveFfmpegPath()!)
                {
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                foreach (var segment in _segments)
                {
                    psi.ArgumentList.Add("-i");
                    psi.ArgumentList.Add(segment);
                }
                psi.ArgumentList.Add("-filter_complex");
                psi.ArgumentList.Add(string.Concat(Enumerable.Range(0, _segments.Count).Select(i => $"[{i}:a]"))
                    + $"concat=n={_segments.Count}:v=0:a=1[out]");
                foreach (var arg in new[] { "-map", "[out]", "-ar", "16000", "-ac", "1", _sessionPath })
                    psi.ArgumentList.Add(arg);
                using var process = Process.Start(psi)!;
                var errors = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                var log = await errors;
                if (process.ExitCode != 0)
                {
                    LastError = log;
                    return null;
                }
            }
            return _sessionPath;
        }
        finally
        {
            foreach (var segment in _segments)
            {
                try { File.Delete(segment); } catch (IOException) { }
            }
            _segments.Clear();
            _sessionPath = null;
        }
    }

    private static string? ResolveFfmpegPath() =>
        CommonFfmpegPaths.FirstOrDefault(p => p == "ffmpeg" || File.Exists(p));

    private static string BuildFfmpegArgs(string outputPath)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return $"-y -f avfoundation -i \":{AudioInputs.SelectedIndex}\" -ar 16000 -ac 1 \"{outputPath}\"";

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return $"-y -f alsa -i default -ar 16000 -ac 1 \"{outputPath}\"";

        return $"-y -f dshow -i audio=\"Microphone\" -ar 16000 -ac 1 \"{outputPath}\"";
    }
}
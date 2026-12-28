using System;
using System.ComponentModel;
using System.Threading;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    internal static string FfmpegPath => CommonFfmpegPaths.First(p => p == "ffmpeg" || File.Exists(p));
    internal const string VoiceFilters = "highpass=f=65,afftdn=nr=6:nf=-50:tn=1,dynaudnorm=f=80:g=5:p=0.90:m=3:r=0.16:t=0.008,";
    public volatile float Level;
    private Process? _ffmpeg;
    private string? _currentPath;
    private Task _writePart = Task.CompletedTask;
    private RecordingSession? _session;
    private readonly System.Text.StringBuilder _log = new();
    public bool CaptureEnded => _ffmpeg is { HasExited: true } || _writePart.IsFaulted;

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

        try
        {
            _session ??= RecordingSession.Create(RecordingsDirectory,
                _directory == null ? AppSettings.AllFolders : new[] { _directory });
            _currentPath = _session.NextPart();
            var info = new ProcessStartInfo(FfmpegPath)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            var (format, device) = OperatingSystem.IsMacOS() ? ("avfoundation", $":{AudioInputs.SelectedIndex}")
                : OperatingSystem.IsLinux() ? ("alsa", "default") : ("dshow", "audio=Microphone");
            foreach (var arg in new[] { "-nostats", "-hide_banner", "-n", "-f", format, "-i", device,
                "-af", (_session.Enhance ? VoiceFilters : "") + "astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.Peak_level",
                "-ar", _session.SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture), "-ac", "1", "-f", _session.BytesPerSample == 3 ? "s24le" : "s16le", "-flush_packets", "1", "pipe:1" })
                info.ArgumentList.Add(arg);
            _ffmpeg = new Process { StartInfo = info };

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
            _writePart = WritePartAsync(_ffmpeg, _currentPath);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (_ffmpeg != null)
            {
                try { if (!_ffmpeg.HasExited) _ffmpeg.Kill(); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
                _ffmpeg.Dispose();
                _ffmpeg = null;
            }
            ReleaseSession();
            LastError = errorMessage = UiLanguage.Get("RecordError") + ex.Message;
            return false;
        }
    }

    // A closed pipe also stops FFmpeg from continuing to record after an app crash.
    private static async Task WritePartAsync(Process process, string path)
    {
        using var audio = process.StandardOutput.BaseStream;
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, useAsync: true);
        await audio.CopyToAsync(file).ConfigureAwait(false);
        file.Flush(flushToDisk: true);
    }

    private void ReleaseSession()
    {
        _session?.DiscardIfEmpty();
        _session?.Dispose();
        _session = null;
    }

    public async Task<bool> PauseRecordingAsync()
    {
        if (_ffmpeg is not { } process) return false;
        try
        {
            var ended = process.HasExited;
            if (!ended)
            {
                try { await process.StandardInput.WriteLineAsync("q"); }
                catch (IOException) { }
                catch (InvalidOperationException) { }
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                await process.WaitForExitAsync();
                ended = true;
            }
            await _writePart;
            if (!ended && process.ExitCode == 0 && File.Exists(_currentPath) && new FileInfo(_currentPath!).Length >= _session!.BytesPerSample)
                return true;
            LastError = _log.Length == 0 ? UiLanguage.Get("NoSamples") : _log.ToString();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            LastError = ex.Message;
        }
        finally
        {
            process.Dispose();
            _ffmpeg = null;
            Level = 0;
        }
        ReleaseSession();
        return false;
    }

    public async Task<string?> StopRecordingAsync()
    {
        if (_ffmpeg != null && !await PauseRecordingAsync()) return null;
        if (_session is not { } session) return null;
        try { return await Task.Run(session.Publish); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LastError = ex.Message;
            return null;
        }
        finally
        {
            session.Dispose();
            _session = null;
        }
    }
}

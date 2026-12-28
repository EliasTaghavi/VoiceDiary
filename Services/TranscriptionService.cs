using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public class TranscriptionService
{
    private static readonly string[] CommonWhisperPaths =
    [
        "/opt/homebrew/bin/whisper-cli", "/usr/local/bin/whisper-cli", "/usr/bin/whisper-cli", "whisper-cli"
    ];

    public static string VadPath => Path.Combine(AppSettings.ModelsDirectory, "ggml-silero-v6.2.0.bin");
    public string? LastError { get; private set; }
    public static string Language => AppSettings.Options.Speech switch { "en" => "en", "auto" => "auto", _ => "fa" };

    // Whisper uses preceding speech as context, not a list of instructions.
    internal static string? InitialPrompt(string language) => language switch
    {
        "fa" => "این یادداشتِ روزانهٔ من است. می‌خواهم دربارهٔ چیزهایی که امروز برایم اتفاق افتاد صحبت کنم.",
        "en" => "This is my personal journal. I’d like to talk about what happened today.",
        _ => null
    };

    internal static string DetectedLanguage(string log)
    {
        var match = Regex.Match(log, @"auto-detected language:\s*(fa|en)\b");
        return match.Success ? match.Groups[1].Value : "auto";
    }

    private static async Task<(int Exit, string Log)> RunAsync(string model, string wav, string language,
        string? prefix, bool vad, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(CommonWhisperPaths.First(p => p == "whisper-cli" || File.Exists(p)))
        {
            RedirectStandardError = true, RedirectStandardOutput = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        void Add(params string[] args)
        {
            foreach (var arg in args) psi.ArgumentList.Add(arg);
        }
        Add("-m", model, "-f", wav, "-l", language);
        if (vad) Add("--vad", "-vm", VadPath, "-vt", "0.40", "-vspd", "150", "-vsd", "500", "-vp", "180");
        if (prefix == null) Add("--detect-language");
        else
        {
            Add("-otxt", "-nt", "-of", prefix, "--beam-size", "8", "--best-of", "5");
            if (InitialPrompt(language) is { } prompt) Add("--prompt", prompt);
        }

        using var process = Process.Start(psi)!;
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        });
        var stderr = process.StandardError.ReadToEndAsync();
        var drain = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        await Task.WhenAll(process.WaitForExitAsync(), drain, stderr);
        token.ThrowIfCancellationRequested();
        return (process.ExitCode, await stderr);
    }

    public async Task<string?> TranscribeAsync(string wavPath, string language, CancellationToken token)
    {
        LastError = null;
        var model = AppSettings.WhisperModelPath;
        if (!File.Exists(model))
        {
            LastError = UiLanguage.Get("NoFile") + model;
            return null;
        }

        var prefix = wavPath + "." + Guid.NewGuid().ToString("N");
        var generated = prefix + ".txt";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var wave = WaveInfo.Read(wavPath);
            if (wave.SampleRate == 0) throw new IOException(UiLanguage.Get("InvalidRate"));
            deadline.CancelAfter(TimeSpan.FromSeconds(600 + wave.Duration.TotalSeconds * 5));
            var vad = AppSettings.Options.UseVad && File.Exists(VadPath);
            if (language == "auto")
            {
                var detection = await RunAsync(model, wavPath, "auto", null, vad, deadline.Token);
                if (detection.Exit == 0) language = DetectedLanguage(detection.Log);
            }
            var result = await RunAsync(model, wavPath, language, prefix, vad, deadline.Token);
            if (result.Exit != 0 && vad && (result.Log.Contains("failed to load VAD", StringComparison.OrdinalIgnoreCase)
                || result.Log.Contains("failed to initialize VAD", StringComparison.OrdinalIgnoreCase)
                || result.Log.Contains("unknown argument: --vad", StringComparison.OrdinalIgnoreCase)))
            {
                File.Delete(generated);
                result = await RunAsync(model, wavPath, language, prefix, false, deadline.Token);
            }
            if (result.Exit != 0)
            {
                LastError = UiLanguage.Get("WhisperError") + result.Log;
                return null;
            }
            var text = File.Exists(generated) ? (await File.ReadAllTextAsync(generated, deadline.Token)).Trim() : "";
            if (text.Length == 0)
            {
                LastError = UiLanguage.Get("NoSpeechDetected");
                return null;
            }
            File.Move(generated, wavPath + ".txt", overwrite: false);
            return text;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            LastError = UiLanguage.Get("WhisperTimeout");
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            LastError = UiLanguage.Get("WhisperError") + ex.Message;
            return null;
        }
        finally
        {
            try { File.Delete(generated); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

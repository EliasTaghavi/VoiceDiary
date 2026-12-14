using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public class TranscriptionService
{
    private static readonly string[] CommonWhisperPaths =
    {
        "/opt/homebrew/bin/whisper-cli",  // Homebrew روی Apple Silicon
        "/usr/local/bin/whisper-cli",     // Homebrew روی اینتل مک
        "/usr/bin/whisper-cli",           // لینوکس
        "whisper-cli",                    // fallback: امید به PATH
    };

    public string? LastError { get; private set; }

    public string Language => AppSettings.Options.Speech switch { "en" => "en", "auto" => "auto", _ => "fa" };

    /// <summary>
    /// فایل wav را به متن تبدیل می‌کند و یک فایل .md هم‌نام در همان پوشه می‌سازد.
    /// </summary>
    public async Task<string?> TranscribeToMarkdownAsync(string wavPath)
    {
        LastError = null;

        if (!File.Exists(AppSettings.WhisperModelPath))
        {
            LastError = $"فایل مدل پیدا نشد: {AppSettings.WhisperModelPath}";
            return null;
        }

        var whisperPath = ResolveWhisperPath();
        if (whisperPath is null)
        {
            LastError = "whisper-cli پیدا نشد. با «brew install whisper-cpp» نصبش کن.";
            return null;
        }

        var generatedTxtPath = wavPath + ".txt"; // خروجی -otxt همیشه با همین الگو ساخته می‌شود
        if (File.Exists(generatedTxtPath))
            File.Delete(generatedTxtPath);

        var psi = new ProcessStartInfo
        {
            FileName = whisperPath,
            Arguments = $"-m \"{AppSettings.WhisperModelPath}\" -f \"{wavPath}\" -l {Language} -otxt -nt",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            using var process = Process.Start(psi)!;
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            if (!File.Exists(generatedTxtPath))
            {
                LastError = await stderrTask;
                return null;
            }

            var text = (await File.ReadAllTextAsync(generatedTxtPath)).Trim();
            var mdPath = Path.ChangeExtension(wavPath, ".md");
            await File.WriteAllTextAsync(mdPath, text);

            return mdPath;
        }
        catch (Win32Exception ex)
        {
            LastError = $"اجرای whisper-cli شکست خورد: {ex.Message}";
            return null;
        }
    }

    private static string? ResolveWhisperPath() =>
        CommonWhisperPaths.FirstOrDefault(p => p == "whisper-cli" || File.Exists(p));
}
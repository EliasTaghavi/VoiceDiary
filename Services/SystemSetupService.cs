using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public class SystemSetupService
{
    private static readonly string[] BrewPaths = { "/opt/homebrew/bin/brew", "/usr/local/bin/brew" };

    public bool IsHomebrewInstalled() => BrewPaths.Any(File.Exists);

    public bool IsCommandInstalled(string command) =>
        new[] { $"/opt/homebrew/bin/{command}", $"/usr/local/bin/{command}", $"/usr/bin/{command}" }
            .Any(File.Exists);

    /// <summary>
    /// یک پنجره Terminal باز می‌کند و اسکریپت نصب Homebrew را مستقیماً اجرا می‌کند
    /// (چون این اسکریپت ممکن است رمز عبور کاربر را بخواهد، نمی‌توان آن را بی‌صدا از داخل برنامه اجرا کرد).
    /// </summary>
    public void OpenTerminalWithHomebrewInstall()
    {
        const string installCmd =
            "/bin/bash -c \\\"$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)\\\"";

        var script = $"tell application \"Terminal\" to do script \"{installCmd}\"";
        Process.Start(new ProcessStartInfo("osascript", $"-e '{script}'")
        {
            UseShellExecute = false,
        });
    }

    public Task RunBrewInstallAsync(string package, IProgress<string> log, CancellationToken ct = default) =>
        RunStreamedAsync(ResolveBrew(), new[] { "install", package }, log, ct);

    public Task RunBrewServiceStartAsync(string service, IProgress<string> log, CancellationToken ct = default) =>
        RunStreamedAsync(ResolveBrew(), new[] { "services", "start", service }, log, ct);

    public Task RunOllamaPullAsync(string model, IProgress<string> log, CancellationToken ct = default) =>
        RunStreamedAsync(ResolveCommand("ollama"), new[] { "pull", model }, log, ct);

    public async Task DownloadFileAsync(
        string url, string destPath, IProgress<int> percent, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

        using var http = new HttpClient();
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        await using var httpStream = await response.Content.ReadAsStreamAsync(ct);
        await using var fileStream = File.Create(destPath);

        var buffer = new byte[81920];
        long readSoFar = 0;
        int bytesRead;
        while ((bytesRead = await httpStream.ReadAsync(buffer, ct)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
            readSoFar += bytesRead;
            if (totalBytes > 0)
                percent.Report((int)(readSoFar * 100 / totalBytes));
        }
    }

    private static async Task RunStreamedAsync(
        string fileName, string[] args, IProgress<string> log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) log.Report(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) log.Report(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(ct);

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"دستور «{fileName} {string.Join(' ', args)}» با خطا تمام شد.");
    }

    private static string ResolveBrew() => BrewPaths.FirstOrDefault(File.Exists) ?? "brew";

    private static string ResolveCommand(string command) =>
        new[] { $"/opt/homebrew/bin/{command}", $"/usr/local/bin/{command}" }
            .FirstOrDefault(File.Exists) ?? command;
}
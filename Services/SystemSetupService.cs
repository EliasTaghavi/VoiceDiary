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
        Process.Start(new ProcessStartInfo("osascript")
        {
            ArgumentList = { "-e", script },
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

        var partial = destPath + ".part";
        var offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get,url);
        if (offset > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset,null);
        using var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if ((int)response.StatusCode == 416 && offset > 0)
        {
            File.Delete(partial);
            await DownloadFileAsync(url,destPath,percent,ct);
            return;
        }
        response.EnsureSuccessStatusCode();
        if ((int)response.StatusCode != 206) offset = 0;
        else if (response.Content.Headers.ContentRange?.From != offset) throw new IOException(UiLanguage.Get("InvalidRange"));
        var total = response.Content.Headers.ContentRange?.Length ?? (response.Content.Headers.ContentLength + offset);
        var current = offset;
        var last = -1;
        await using (var input = await response.Content.ReadAsStreamAsync(ct))
        await using (var output = new FileStream(partial,offset>0 ? FileMode.Append : FileMode.Create,FileAccess.Write,FileShare.Read,81920,true))
        {
            var buffer = new byte[81920];
            int n;
            while ((n = await input.ReadAsync(buffer,ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0,n),ct);
                current += n;
                if (total > 0 && (int)(100*current/total.Value) != last)
                    percent.Report(last = (int)(100*current/total.Value));
            }
        }
        ct.ThrowIfCancellationRequested();
        if (current == 0 || (total.HasValue && current != total)) throw new IOException(UiLanguage.Get("Incomplete"));
        File.Move(partial,destPath,true);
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
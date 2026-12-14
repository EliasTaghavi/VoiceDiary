using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public static class ModelManager
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri("http://localhost:11434/"), Timeout = Timeout.InfiniteTimeSpan };
    public static (string Cpu,long Bytes) Hardware()
    {
        var cpu = RuntimeInformation.OSArchitecture.ToString();
        long memory = 0;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                string Read(string key)
                {
                    using var process = Process.Start(new ProcessStartInfo("/usr/sbin/sysctl","-n "+key)
                        {RedirectStandardOutput=true,UseShellExecute=false})!;
                    return process.StandardOutput.ReadToEnd().Trim();
                }
                long.TryParse(Read("hw.memsize"),out memory);
                cpu = Read("machdep.cpu.brand_string");
            }
            else if (OperatingSystem.IsLinux())
            {
                cpu = File.ReadLines("/proc/cpuinfo").First(x=>x.StartsWith("model name")).Split(':')[1].Trim();
                memory = long.Parse(File.ReadLines("/proc/meminfo").First().Split(' ',StringSplitOptions.RemoveEmptyEntries)[1])*1024;
            }
        }
        catch (Exception) { }
        return (cpu,memory);
    }

    public static async Task<Dictionary<string,long>> InstalledAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("api/tags",timeout.Token));
        return doc.RootElement.GetProperty("models").EnumerateArray().ToDictionary(
            m=>m.GetProperty("name").GetString()!,m=>m.GetProperty("size").GetInt64());
    }

    public static async Task PullAsync(string name, Action<int,string> progress,CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,"api/pull")
            {Content=JsonContent.Create(new {model=name,stream=true})};
        using var response = await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is string line)
        {
            using var json = JsonDocument.Parse(line);
            var item = json.RootElement;
            if (item.TryGetProperty("error",out var error)) throw new IOException(error.GetString());
            var status = item.GetProperty("status").GetString()!;
            if (status=="success") return;
            var percent = item.TryGetProperty("total",out var total) && total.GetInt64()>0 &&
                item.TryGetProperty("completed",out var done) ? (int)(100d*done.GetInt64()/total.GetInt64()) : -1;
            progress(percent,status);
        }
        throw new IOException("ارتباط با Ollama پیش از پایان دانلود قطع شد.");
    }

    public static async Task TestAsync(int kind,string name)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        if (kind == 0)
        {
            var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".wav");
            try
            {
                using (var w = new BinaryWriter(File.Create(path)))
                {
                    w.Write("RIFF"u8); w.Write(64036); w.Write("WAVEfmt "u8); w.Write(16);
                    w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000);
                    w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(64000); w.Write(new byte[64000]);
                }
                var exe = new[]{"/opt/homebrew/bin/whisper-cli","/usr/local/bin/whisper-cli","/usr/bin/whisper-cli"}.FirstOrDefault(File.Exists) ?? "whisper-cli";
                var info = new ProcessStartInfo(exe){RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false};
                foreach(var a in new[]{"-m",name,"-f",path,"-l","fa","-nt"}) info.ArgumentList.Add(a);
                using var process = Process.Start(info)!;
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                try { await process.WaitForExitAsync(ct); }
                catch(OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw; }
                await output;
                var log = await errors;
                if(process.ExitCode!=0 || log.Contains("failed to",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("اجرای Whisper ناموفق بود. "+log[^Math.Min(240,log.Length)..]);
            }
            finally { File.Delete(path); }
            return;
        }
        using var result = kind==1
            ? await Http.PostAsJsonAsync("api/generate",new {model=name,prompt="Reply with OK",stream=false,options=new {num_predict=32}},ct)
            : await Http.PostAsJsonAsync("api/embed",new {model=name,input="آزمون"},ct);
        result.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await result.Content.ReadAsStringAsync(ct));
        if(kind==1 ? string.IsNullOrWhiteSpace(body.RootElement.GetProperty("response").GetString())
                   : body.RootElement.GetProperty("embeddings")[0].GetArrayLength()==0)
            throw new IOException("پاسخ مدل خالی بود.");
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public static class AudioInputs
{
    private static (int Index,string Name)[] _devices = [];
    public static int SelectedIndex => _devices.FirstOrDefault(x=>x.Name == AppSettings.Options.Microphone).Index;
    public static async Task<string[]> ListAsync()
    {
        if (!OperatingSystem.IsMacOS()) return [];
        var exe = new[]{"/opt/homebrew/bin/ffmpeg","/usr/local/bin/ffmpeg"}.FirstOrDefault(File.Exists) ?? "ffmpeg";
        using var process = Process.Start(new ProcessStartInfo(exe,"-hide_banner -f avfoundation -list_devices true -i dummy")
            {RedirectStandardError=true,UseShellExecute=false})!;
        var log = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var section = log.Split("AVFoundation audio devices:");
        if (section.Length < 2) return [];
        _devices = Regex.Matches(section[^1],@"\[(\d+)\]\s+([^\r\n]+)")
            .Select(m=>(int.Parse(m.Groups[1].Value),m.Groups[2].Value.Trim())).ToArray();
        return _devices.Select(x=>x.Name).Distinct().ToArray();
    }
}

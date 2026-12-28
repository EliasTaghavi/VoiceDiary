using System;
using System.IO;

namespace VoiceDiary.Services;

internal readonly record struct WaveInfo(int SampleRate, TimeSpan Duration)
{
    internal static WaveInfo Read(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (file.Length < 12 || reader.ReadUInt32() != 0x46464952) return default;
        file.Position = 8;
        if (reader.ReadUInt32() != 0x45564157) return default;
        int rate = 0, bytesPerSecond = 0;
        while (file.Position + 8 <= file.Length)
        {
            var chunk = reader.ReadUInt32();
            var size = reader.ReadUInt32();
            var next = file.Position + size + (size & 1);
            if (chunk == 0x20746D66 && size >= 16 && next <= file.Length) // fmt
            {
                file.Position += 4;
                rate = reader.ReadInt32();
                bytesPerSecond = reader.ReadInt32();
            }
            if (chunk == 0x61746164 && rate > 0 && bytesPerSecond > 0) // data
            {
                var bytes = Math.Min(size, file.Length - file.Position);
                return new(rate, TimeSpan.FromSeconds((double)bytes / bytesPerSecond));
            }
            file.Position = next;
        }
        return default;
    }
}

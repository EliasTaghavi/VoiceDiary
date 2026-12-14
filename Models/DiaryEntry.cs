using System;
using System.IO;

namespace VoiceDiary.Models;

public class DiaryEntry
{
    public required DateTime Timestamp { get; init; }
    public required string WavPath { get; init; }
    public required string TxtPath { get; init; }
    public required string MdPath { get; init; }

    public bool HasWav => File.Exists(WavPath);
    public bool HasTxt => File.Exists(TxtPath);
    public bool HasMd => File.Exists(MdPath);

    public string DisplayDate => Timestamp.ToString("yyyy/MM/dd — HH:mm");
}
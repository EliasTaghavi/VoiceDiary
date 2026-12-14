using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public class ArchiveService
{
    public string RecordingsDirectory => AppSettings.Folder;

    public List<DiaryEntry> LoadEntries()
    {


        var entries = new List<DiaryEntry>();

        foreach (var folder in AppSettings.AllFolders.Where(Directory.Exists))
        foreach (var wavFile in Directory.EnumerateFiles(folder, "*.wav"))
        {
            var baseName = Path.GetFileNameWithoutExtension(wavFile); // "20260923_184945"

            if (!DateTime.TryParseExact(baseName, "yyyyMMdd_HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
                continue;

            entries.Add(new DiaryEntry
            {
                Timestamp = timestamp,
                WavPath = wavFile,
                TxtPath = Path.Combine(folder, baseName + ".wav.txt"),
                MdPath = Path.Combine(folder, baseName + ".md"),
            });
        }

        return entries.DistinctBy(e=>e.Timestamp).OrderByDescending(e => e.Timestamp).ToList();
    }
}
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public class ArchiveService
{
    public string RecordingsDirectory { get; }

    public ArchiveService()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        RecordingsDirectory = Path.Combine(docs, "VoiceDiary", "Recordings");
    }

    public List<DiaryEntry> LoadEntries()
    {
        if (!Directory.Exists(RecordingsDirectory))
            return new List<DiaryEntry>();

        var entries = new List<DiaryEntry>();

        foreach (var wavFile in Directory.GetFiles(RecordingsDirectory, "*.wav"))
        {
            var baseName = Path.GetFileNameWithoutExtension(wavFile); // "20260923_184945"

            if (!DateTime.TryParseExact(baseName, "yyyyMMdd_HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
                continue;

            entries.Add(new DiaryEntry
            {
                Timestamp = timestamp,
                WavPath = wavFile,
                TxtPath = Path.Combine(RecordingsDirectory, baseName + ".wav.txt"),
                MdPath = Path.Combine(RecordingsDirectory, baseName + ".md"),
            });
        }

        return entries.OrderByDescending(e => e.Timestamp).ToList();
    }
}
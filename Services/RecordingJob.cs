using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

// Only the speech language is stored. Derive the audio path from the marker
// in the recording folder, never from a path supplied in its contents.
internal sealed record RecordingJob(string Wav, string Language)
{
    public string Key => Path.GetFileNameWithoutExtension(Wav);
    public string Marker => Wav + ".queue";

    public async Task SaveMarkerAsync()
    {
        var temp = Marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, Language);
            File.Move(temp, Marker, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    public static (List<RecordingJob> Jobs, string Errors) Pending(string[] folders)
    {
        var jobs = new List<RecordingJob>();
        var errors = new List<string>();
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            string[] markers;
            try { markers = Directory.GetFiles(folder, "*.wav.queue"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(ex.Message);
                continue;
            }
            foreach (var marker in markers)
            {
                var wav = Path.ChangeExtension(marker, null)!;
                if (!File.Exists(wav) || !DateTime.TryParseExact(Path.GetFileNameWithoutExtension(wav),
                    "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
                try
                {
                    if (new FileInfo(marker).Length > 8) { errors.Add(Path.GetFileName(marker)); continue; }
                    var language = File.ReadAllText(marker);
                    if (language is "fa" or "en" or "auto") jobs.Add(new(wav, language));
                    else errors.Add(Path.GetFileName(marker));
                }
                catch (FileNotFoundException) { /* Job finished during the scan. */ }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors.Add(ex.Message);
                }
            }
        }
        jobs.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        return (jobs, string.Join(Environment.NewLine, errors));
    }

    public async Task RunAsync(DiaryIndexService index, Action<string> stage, CancellationToken token)
    {
        var store = TimelineStore.Shared;
        if ((await store.HiddenAsync()).Contains(Key)) return;
        var markdown = Path.ChangeExtension(Wav, ".md");
        var rawPath = Wav + ".txt";
        var fallback = false;
        MemoryDetails? generated = null;
        if (!File.Exists(markdown))
        {
            stage("Transcribing");
            var whisper = new TranscriptionService();
            var raw = File.Exists(rawPath) ? await File.ReadAllTextAsync(rawPath, token)
                : await whisper.TranscribeAsync(Wav, Language, token);
            if (string.IsNullOrWhiteSpace(raw))
                throw new IOException(whisper.LastError ?? UiLanguage.Get("NoSpeechDetected"));

            stage("Formatting");
            var formatted = await new OllamaService().FormatAsMarkdownAsync(raw, token);
            fallback = string.IsNullOrWhiteSpace(formatted);
            token.ThrowIfCancellationRequested();
            // The archive editor can save a note while the model is working.
            // Publish only if the user hasn't created one in the meantime.
            if (!File.Exists(markdown))
            {
                var tmp = markdown + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllTextAsync(tmp, fallback ? raw : formatted!, token);
                    File.Move(tmp, markdown, overwrite: false);
                }
                finally { File.Delete(tmp); }
                await store.UpdateAsync(Wav, null);
                generated = await store.DetailsAsync(Key);
            }
        }

        token.ThrowIfCancellationRequested();
        if ((await store.HiddenAsync()).Contains(Key)) return;
        stage("Indexing");
        var indexed = await index.IndexEntryAsync(store.Entry(Key), token);
        if (!indexed) throw new IOException(index.LastError ?? UiLanguage.Get("IndexFail"));
        if (fallback) { stage("QueueRaw"); return; }

        if (generated == null) return;
        stage("QueueMetadata");
        try
        {
            var suggested = await TimelineStore.SuggestAsync(generated, token);
            token.ThrowIfCancellationRequested();
            await store.EditAsync(Key, generated, suggested);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            // Generated titles are optional. Keep the existing preview on conflicts.
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class MainWindowViewModel
{
    // Queue mutations and bindings stay on the UI thread. Only one job runs at a time.
    private readonly Queue<(RecordingJob Job, Task Ready)> _waiting = new();
    private readonly Dictionary<string, (RecordingJob Job, string Stage, string Error)> _failed = new();
    private readonly CancellationTokenSource _shutdown = new();
    private RecordingJob? _active;
    private string _stage = "";
    private string _scanError = "";
    [ObservableProperty] private string _queueStatus = "";
    [ObservableProperty] private string _queueErrors = "";
    [ObservableProperty] private bool _queueBusy;
    [ObservableProperty] private bool _canRetryQueue;

    public void StopQueue() => _shutdown.Cancel();

    private async Task QueueRecordingAsync(string wav, string? weather, bool closing = false)
    {
        var job = new RecordingJob(wav, TranscriptionService.Language);
        try
        {
            await job.SaveMarkerAsync();
        }
        catch (Exception ex)
        {
            _failed[wav] = (job, "QueuePrepare", ex.Message);
            RefreshQueueLabels();
            if (closing) throw;
            return;
        }
        if (!closing) Enqueue(job, RegisterAudioAsync(wav, weather));
    }

    private async Task RegisterAudioAsync(string wav, string? weather)
    {
        await TimelineStore.Shared.UpdateAsync(wav, weather);
        if (_shutdown.IsCancellationRequested) return;
        ArchiveViewModel.RefreshIfOpened();
        MetadataChanged?.Invoke();
    }

    public async Task RestoreQueueAsync()
    {
        var folders = AppSettings.AllFolders;
        _scanError = "";
        try
        {
            var (jobs, errors) = await Task.Run(() => RecordingJob.Pending(folders));
            _scanError = errors;
            foreach (var job in jobs)
                if (File.Exists(job.Marker) && !_failed.ContainsKey(job.Wav)) Enqueue(job);
        }
        catch (Exception ex) { _scanError = ex.Message; }
        RefreshQueueLabels();
    }

    [RelayCommand]
    private async Task RetryQueueAsync()
    {
        foreach (var failure in _failed.Values.ToArray())
        {
            var job = failure.Job;
            _failed.Remove(job.Wav);
            if (failure.Stage == "QueuePrepare")
            {
                try
                {
                    await job.SaveMarkerAsync();
                    await RegisterAudioAsync(job.Wav, null);
                }
                catch (Exception ex) { _failed[job.Wav] = (job, failure.Stage, ex.Message); continue; }
            }
            Enqueue(job);
        }
        if (_scanError.Length != 0) await RestoreQueueAsync();
        RefreshQueueLabels();
    }

    private void Enqueue(RecordingJob job, Task? ready = null)
    {
        if (_shutdown.IsCancellationRequested || _active?.Wav == job.Wav || _waiting.Any(j => j.Job.Wav == job.Wav)) return;
        _waiting.Enqueue((job, ready ?? Task.CompletedTask));
        if (_active == null) _ = DrainQueueAsync();
        else RefreshQueueLabels();
    }

    private async Task DrainQueueAsync()
    {
        var token = _shutdown.Token;
        while (!token.IsCancellationRequested && _waiting.TryDequeue(out var item))
        {
            var job = item.Job;
            _active = job;
            _stage = "QueuePrepare";
            RefreshQueueLabels();
            void SetStage(string stage) => Dispatcher.UIThread.Invoke(() =>
            {
                if (_active != job || token.IsCancellationRequested) return;
                _stage = stage;
                RefreshQueueLabels();
            });
            try
            {
                await item.Ready;
                token.ThrowIfCancellationRequested();
                await Task.Run(() => job.RunAsync(_index, SetStage, token), token);
                token.ThrowIfCancellationRequested();
                File.Delete(job.Marker);
                if (_stage != "QueueRaw") _stage = "QueueDone";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _failed[job.Wav] = (job, _stage, ex.Message);
                _stage = "";
            }
            _active = null;
            RefreshQueueLabels();
            ArchiveViewModel.RefreshIfOpened();
            MetadataChanged?.Invoke();
        }
    }

    private void RefreshQueueLabels()
    {
        QueueBusy = _active != null;
        QueueStatus = _active == null ? (_stage.Length == 0 ? "" : UiLanguage.Get(_stage))
            : string.Format(UiLanguage.Get("QueueProgress"), UiLanguage.Get(_stage),
                _active.Key[9..11] + ":" + _active.Key[11..13], _waiting.Count);
        CanRetryQueue = _failed.Count > 0 || _scanError.Length > 0;
        QueueErrors = string.Join(Environment.NewLine, _failed.Values.Select(f =>
            $"{f.Job.Key} · {UiLanguage.Get(f.Stage)} {UiLanguage.Translate(f.Error)}")
            .Append(_scanError.Length == 0 ? "" : UiLanguage.Get("QueueScan") + " · " + _scanError)
            .Where(s => s.Length > 0));
    }
}

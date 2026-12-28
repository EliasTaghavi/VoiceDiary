using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly AudioRecorderService _recorder = new();
    public float Level => _recorder.Level;


    public ArchiveViewModel ArchiveViewModel { get; } = new();
    public SetupViewModel SetupViewModel { get; } = new();
    public SettingsViewModel SettingsViewModel { get; } = new();


    private readonly DiaryIndexService _index;
    public SearchViewModel SearchViewModel { get; }

    public MainWindowViewModel()
    {
        var searchModel = new OllamaService();
        _index = new DiaryIndexService(searchModel);
        SearchViewModel = new SearchViewModel(_index, searchModel);
    }

    [ObservableProperty] private bool _hasPending;
    [ObservableProperty] private string _details = "";
    public bool CanRecover => !IsRecording && !IsManualSession && !IsProcessing;
    public bool CaptureEnded => IsRecording && !IsProcessing && _recorder.CaptureEnded;
    private int _scan;
    private bool _saving;
    public bool Saving => IsProcessing;

    public async Task ScanPendingAsync()
    {
        var generation = ++_scan;
        var folders = AppSettings.AllFolders;
        try
        {
            var pending = await Task.Run(() => RecordingSession.Pending(folders).Any());
            if (generation == _scan) HasPending = pending;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (generation == _scan) { HasPending = true; Details = ex.Message; }
        }
    }

    [RelayCommand]
    private async Task RecoverAsync()
    {
        if (!CanRecover) return;
        IsProcessing = _saving = true;
        Details = "";
        StatusText = UiLanguage.Get("Recovering");
        try
        {
            var folders = AppSettings.AllFolders;
            var paths = await Task.Run(() => RecordingSession.Pending(folders).ToArray());
            foreach (var path in paths)
            {
                try
                {
                    var wav = await Task.Run(() => RecordingSession.Recover(path));
                    await QueueRecordingAsync(wav, null);
                }
                catch (Exception ex) { Details += Path.GetFileName(path) + " — " + ex.Message + Environment.NewLine; }
            }
            StatusText = UiLanguage.Get(Details.Length > 0 ? "RecoveryFailed" : paths.Length > 0 ? "Recovered" : "Hold");
            ArchiveViewModel.RefreshIfOpened();
        }
        catch (Exception ex) { Details = ex.Message; StatusText = UiLanguage.Get("RecoveryFailed"); }
        finally
        {
            _saving = IsProcessing = false;
            await ScanPendingAsync();
        }
    }

    [ObservableProperty]
    private string _statusText = UiLanguage.Get("Hold");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecover))]
    private bool _isRecording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHoldRecord))]
    [NotifyPropertyChangedFor(nameof(CanToggleRecord))]
    [NotifyPropertyChangedFor(nameof(CanFinishRecord))]
    [NotifyPropertyChangedFor(nameof(CanRecover))]
    private bool _isProcessing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHoldRecord))]
    [NotifyPropertyChangedFor(nameof(CanFinishRecord))]
    [NotifyPropertyChangedFor(nameof(CanRecover))]
    private bool _isManualSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleRecordingLabel))]
    private bool _isPaused;

    public bool CanHoldRecord => !IsProcessing && !IsManualSession;
    public bool CanToggleRecord => !IsProcessing && (!IsRecording || IsManualSession);
    public bool CanFinishRecord => !IsProcessing && IsManualSession;
    public string ToggleRecordingLabel => !IsManualSession ? UiLanguage.Get("Record") : IsPaused ? UiLanguage.Get("Resume") : UiLanguage.Get("PauseRecording");

    partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(CanToggleRecord));
    partial void OnIsManualSessionChanged(bool value) => OnPropertyChanged(nameof(ToggleRecordingLabel));

    [RelayCommand]
    private void StartRecording()
    {
        if (!CanHoldRecord || IsRecording) return;
        Details = "";
        if (_recorder.StartRecording(out var error))
        {
            IsRecording = true;
            StatusText = UiLanguage.Get("RecordingNow");
        }
        else
        {
            Details = error ?? "";
            StatusText = UiLanguage.Get("CaptureFailed");
        }
    }

    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (!CanToggleRecord) return;
        if (IsManualSession && !IsPaused)
        {
            IsProcessing = true;
            _saving = true;
            try
            {
                var ok = await _recorder.PauseRecordingAsync();
                IsRecording = false;
                IsPaused = IsManualSession = ok;
                StatusText = UiLanguage.Get(ok ? "Paused" : "CaptureFailed");
                if (!ok) { Details = _recorder.LastError ?? ""; await ScanPendingAsync(); }
            }
            finally { _saving = IsProcessing = false; }
            return;
        }

        Details = "";
        if (_recorder.StartRecording(out var error))
        {
            IsManualSession = true;
            IsPaused = false;
            IsRecording = true;
            StatusText = UiLanguage.Get("RecordingHint");
        }
        else
        {
            IsPaused = IsManualSession = false;
            Details = error ?? "";
            StatusText = UiLanguage.Get("CaptureFailed");
            await ScanPendingAsync();
        }
    }

    [RelayCommand]
    private async Task FinishRecordingAsync()
    {
        if (CanFinishRecord) await CompleteRecordingAsync();
    }

    [RelayCommand]
    private async Task StopRecordingAsync()
    {
        if (!IsRecording || IsManualSession || IsProcessing) return;
        await CompleteRecordingAsync();
    }

    public async Task<bool> CompleteRecordingAsync(bool closing = false)
    {
        IsProcessing = _saving = true;
        try
        {
            StatusText = UiLanguage.Get("Stopping");
            var wavPath = await _recorder.StopRecordingAsync();
            IsRecording = false;
            IsManualSession = false;
            IsPaused = false;
            if (wavPath is null)
            {
                StatusText = UiLanguage.Get("CaptureFailed");
                Details = _recorder.LastError ?? "";
                await ScanPendingAsync();
                return false;
            }
            _saving = false;
            var sky = SettingsViewModel.Weather.Enabled && !AppSettings.Options.SkipWeatherHistory ? SettingsViewModel.Weather.Snapshot : null;
            StatusText = UiLanguage.Get("AudioSaved");
            await QueueRecordingAsync(wavPath, sky == null ? null : sky.Icon + " " + sky.Text.Split('\n')[0], closing);
            return true;
        }
        catch (Exception ex)
        {
            Details = ex.Message;
            StatusText = UiLanguage.Get(_saving ? "CaptureFailed" : "AudioSaved");
            await ScanPendingAsync();
            return false;
        }
        finally
        {
            IsRecording = false;
            IsManualSession = false;
            IsPaused = false;
            _saving = IsProcessing = false;
        }
    }

    public void Localize()
    {
        StatusText = UiLanguage.Translate(StatusText);
        RefreshQueueLabels();
        OnPropertyChanged(nameof(ToggleRecordingLabel));
    }

    public event Action? MetadataChanged;
}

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
    private readonly TranscriptionService _transcriber = new();
    private readonly OllamaService _ollama = new();

    public ArchiveViewModel ArchiveViewModel { get; } = new();
    public SetupViewModel SetupViewModel { get; } = new();
    public SettingsViewModel SettingsViewModel { get; } = new();


    private readonly DiaryIndexService _index;
    public SearchViewModel SearchViewModel { get; }

    public MainWindowViewModel()
    {
        _index = new DiaryIndexService(_ollama);
        SearchViewModel = new SearchViewModel(_index, _ollama);
    }

    [ObservableProperty]
    private string _statusText = "نگه دارید تا ضبط شود";

    [ObservableProperty]
    private bool _isRecording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHoldRecord))]
    [NotifyPropertyChangedFor(nameof(CanToggleRecord))]
    [NotifyPropertyChangedFor(nameof(CanFinishRecord))]
    private bool _isProcessing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHoldRecord))]
    [NotifyPropertyChangedFor(nameof(CanFinishRecord))]
    private bool _isManualSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleRecordingLabel))]
    private bool _isPaused;

    public bool CanHoldRecord => !IsProcessing && !IsManualSession;
    public bool CanToggleRecord => !IsProcessing && (!IsRecording || IsManualSession);
    public bool CanFinishRecord => !IsProcessing && IsManualSession;
    public string ToggleRecordingLabel => !IsManualSession ? "●  شروع ضبط" : IsPaused ? "▶ ادامه ضبط" : "⏸ مکث ضبط";

    partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(CanToggleRecord));
    partial void OnIsManualSessionChanged(bool value) => OnPropertyChanged(nameof(ToggleRecordingLabel));

    [RelayCommand]
    private void StartRecording()
    {
        if (!CanHoldRecord || IsRecording) return;
        if (_recorder.StartRecording(out var error))
        {
            IsRecording = true;
            StatusText = "در حال ضبط...";
        }
        else
        {
            StatusText = $"خطا: {error}";
        }
    }

    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (!CanToggleRecord) return;
        if (IsManualSession && !IsPaused)
        {
            IsProcessing = true;
            try
            {
                var ok = await _recorder.PauseRecordingAsync();
                IsRecording = false;
                IsPaused = true;
                StatusText = ok ? "ضبط در مکث است — ادامه دهید یا پایان ضبط را بزنید" : $"خطای ضبط: {_recorder.LastError}";
            }
            finally { IsProcessing = false; }
            return;
        }

        if (_recorder.StartRecording(out var error))
        {
            IsManualSession = true;
            IsPaused = false;
            IsRecording = true;
            StatusText = "در حال ضبط — برای مکث دوباره کلیک کنید";
        }
        else StatusText = $"خطا: {error}";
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

    private async Task CompleteRecordingAsync()
    {
        IsProcessing = true;
        try
        {
            StatusText = "در حال پایان ضبط...";
            var wavPath = await _recorder.StopRecordingAsync();
            IsRecording = false;
            IsManualSession = false;
            IsPaused = false;
            if (wavPath is null)
            {
                StatusText = $"ضبط ناموفق. جزئیات:\n{_recorder.LastError}";
                return;
            }
            var sky = SettingsViewModel.Weather.Enabled && !AppSettings.Options.SkipWeatherHistory ? SettingsViewModel.Weather.Snapshot : null;
            try { await ProcessRecordingAsync(wavPath); }
            finally
            {
                await TimelineStore.Shared.UpdateAsync(wavPath, sky == null ? null : sky.Icon + " " + sky.Text.Split('\n')[0]);
                ArchiveViewModel.RefreshIfOpened();
                _ = EnrichAsync(Path.GetFileNameWithoutExtension(wavPath));
            }
        }
        catch (Exception ex)
        {
            StatusText = $"خطا: {ex.Message}";
        }
        finally
        {
            IsRecording = false;
            IsManualSession = false;
            IsPaused = false;
            IsProcessing = false;
        }
    }

    public event Action? MetadataChanged;

    private async Task EnrichAsync(string key)
    {
        try
        {
            var store = TimelineStore.Shared;
            var original = await store.DetailsAsync(key);
            if (string.IsNullOrWhiteSpace(original.Markdown)) return;
            var suggested = await TimelineStore.SuggestAsync(original, default);
            await store.EditAsync(key,original,suggested);
            ArchiveViewModel.RefreshIfOpened();
            MetadataChanged?.Invoke();
        }
        catch (Exception ex)
        {
            // The recording remains usable with its local preview if Ollama is unavailable.
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
        }
    }

    private async Task ProcessRecordingAsync(string wavPath)
    {
        StatusText = "در حال تبدیل به متن...";
        var mdPath = await _transcriber.TranscribeToMarkdownAsync(wavPath);

        if (mdPath is null)
        {
            StatusText = $"تبدیل به متن ناموفق:\n{_transcriber.LastError}";
            return;
        }

        StatusText = "در حال فرمت‌دهی با LLM...";
        var rawText = await File.ReadAllTextAsync(mdPath);
        var formatted = await _ollama.FormatAsMarkdownAsync(rawText);

        if (formatted is not null)
            await File.WriteAllTextAsync(mdPath, formatted);

        var resultMessage = formatted is null
            ? $"فرمت‌دهی ناموفق (متن خام ذخیره شد):\n{_ollama.LastError}"
            : $"ذخیره شد: {Path.GetFileName(mdPath)}";

        StatusText = "در حال آماده‌سازی برای جستجو...";
        var entry = TimelineStore.Shared.Entry(Path.GetFileNameWithoutExtension(wavPath));
        var indexed = entry is not null && await _index.IndexEntryAsync(entry);

        StatusText = indexed
            ? resultMessage
            : $"{resultMessage}\n(ایندکس جستجو انجام نشد: {_index.LastError ?? "خاطره پیدا نشد"})";
    }
}

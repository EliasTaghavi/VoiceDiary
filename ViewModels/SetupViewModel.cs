using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class SetupViewModel : ViewModelBase
{
    private readonly SystemSetupService _setup = new();
    private CancellationTokenSource? _homebrewPollCts;
    private readonly OllamaService _ollama = new();

    public ObservableCollection<WhisperModelOption> WhisperModels { get; } = new(Services.WhisperModels.All);

    [ObservableProperty] private WhisperModelOption? _selectedWhisperModel;
    [ObservableProperty] private string _ollamaModelInput = AppSettings.OllamaModelName;

    [ObservableProperty] private bool _isHomebrewInstalled;
    [ObservableProperty] private bool _isCheckingHomebrew;

    [ObservableProperty] private bool _isFfmpegInstalled;
    [ObservableProperty] private bool _isInstallingFfmpeg;
    [ObservableProperty] private string _ffmpegLog = "";

    [ObservableProperty] private bool _isWhisperReady;
    [ObservableProperty] private bool _isInstallingWhisper;
    [ObservableProperty] private string _whisperLog = "";
    [ObservableProperty] private int _whisperDownloadPercent;

    [ObservableProperty] private bool _isOllamaReady;
    [ObservableProperty] private bool _isInstallingOllama;
    [ObservableProperty] private string _ollamaLog = "";

    [ObservableProperty] private string _embeddingModelInput = AppSettings.EmbeddingModelName;
    [ObservableProperty] private bool _isEmbeddingReady;
    [ObservableProperty] private bool _isInstallingEmbedding;
    [ObservableProperty] private string _embeddingLog = "";

    public SetupViewModel()
    {
        var savedFileName = Path.GetFileName(AppSettings.WhisperModelPath);
        SelectedWhisperModel = WhisperModels.FirstOrDefault(m => m.FileName == savedFileName)
            ?? WhisperModels.FirstOrDefault(m => m.Recommended)
            ?? WhisperModels.FirstOrDefault();
        RefreshStatuses();
    }

    public void RefreshStatuses()
    {
        IsHomebrewInstalled = _setup.IsHomebrewInstalled();
        IsFfmpegInstalled = _setup.IsCommandInstalled("ffmpeg");
        IsWhisperReady = _setup.IsCommandInstalled("whisper-cli") && File.Exists(AppSettings.WhisperModelPath);
        IsOllamaReady = _setup.IsCommandInstalled("ollama");
        _ = RefreshEmbeddingStatusAsync();
    }

    [RelayCommand]
    private void OpenHomebrewInstall()
    {
        _setup.OpenTerminalWithHomebrewInstall();
        StartPollingHomebrew();
    }

    private void StartPollingHomebrew()
    {
        _homebrewPollCts?.Cancel();
        _homebrewPollCts = new CancellationTokenSource();
        var ct = _homebrewPollCts.Token;
        IsCheckingHomebrew = true;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(3000, ct);
                if (_setup.IsHomebrewInstalled())
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        IsHomebrewInstalled = true;
                        IsCheckingHomebrew = false;
                    });
                    return;
                }
            }
        }, ct);
    }

    [RelayCommand]
    private async Task InstallFfmpegAsync()
    {
        IsInstallingFfmpeg = true;
        FfmpegLog = "";
        var progress = new Progress<string>(line => FfmpegLog += line + "\n");

        try
        {
            await _setup.RunBrewInstallAsync("ffmpeg", progress);
            IsFfmpegInstalled = true;
        }
        catch (Exception ex)
        {
            FfmpegLog += $"\nخطا: {ex.Message}";
        }
        finally
        {
            IsInstallingFfmpeg = false;
        }
    }

    [RelayCommand]
    private async Task InstallWhisperAsync()
    {
        if (SelectedWhisperModel is null) return;

        IsInstallingWhisper = true;
        WhisperLog = "";
        WhisperDownloadPercent = 0;
        var progress = new Progress<string>(line => WhisperLog += line + "\n");

        try
        {
            if (!_setup.IsCommandInstalled("whisper-cli"))
                await _setup.RunBrewInstallAsync("whisper-cpp", progress);

            var destPath = Path.Combine(AppSettings.ModelsDirectory, SelectedWhisperModel.FileName);
            if (!File.Exists(destPath))
            {
                WhisperLog += $"در حال دانلود {SelectedWhisperModel.DisplayName}...\n";
                var dlProgress = new Progress<int>(p => WhisperDownloadPercent = p);
                await _setup.DownloadFileAsync(SelectedWhisperModel.Url, destPath, dlProgress);
            }

            AppSettings.WhisperModelPath = destPath;
            IsWhisperReady = true;
            WhisperLog += "تمام شد ✅";
        }
        catch (Exception ex)
        {
            WhisperLog += $"\nخطا: {ex.Message}";
        }
        finally
        {
            IsInstallingWhisper = false;
        }
    }

    [RelayCommand]
    private async Task InstallOllamaAsync()
    {
        IsInstallingOllama = true;
        OllamaLog = "";
        var progress = new Progress<string>(line => OllamaLog += line + "\n");

        try
        {
            if (!_setup.IsCommandInstalled("ollama"))
                await _setup.RunBrewInstallAsync("ollama", progress);

            await _setup.RunBrewServiceStartAsync("ollama", progress);

            var modelName = string.IsNullOrWhiteSpace(OllamaModelInput)
                ? "gemma4:e4b-it-qat"
                : OllamaModelInput.Trim();

            OllamaLog += $"در حال دانلود مدل {modelName}...\n";
            await _setup.RunOllamaPullAsync(modelName, progress);

            AppSettings.OllamaModelName = modelName;
            IsOllamaReady = true;
            OllamaLog += "تمام شد ✅";
        }
        catch (Exception ex)
        {
            OllamaLog += $"\nخطا: {ex.Message}";
        }
        finally
        {
            IsInstallingOllama = false;
        }
    }

    private async Task RefreshEmbeddingStatusAsync() =>
        IsEmbeddingReady = await _ollama.IsModelInstalledAsync(AppSettings.EmbeddingModelName);

    [RelayCommand]
    private async Task InstallEmbeddingAsync()
    {
        IsInstallingEmbedding = true;
        EmbeddingLog = "";
        var progress = new Progress<string>(line => EmbeddingLog += line + "\n");

        try
        {
            var modelName = string.IsNullOrWhiteSpace(EmbeddingModelInput)
                ? "bge-m3"
                : EmbeddingModelInput.Trim();

            EmbeddingLog += $"در حال دانلود مدل {modelName}...\n";
            await _setup.RunOllamaPullAsync(modelName, progress);

            AppSettings.EmbeddingModelName = modelName;
            IsEmbeddingReady = true;
            EmbeddingLog += "تمام شد ✅";
        }
        catch (Exception ex)
        {
            EmbeddingLog += $"\nخطا: {ex.Message}\nمطمئن شو مرحله ۴ (Ollama) کامل شده و Ollama در حال اجراست.";
        }
        finally
        {
            IsInstallingEmbedding = false;
        }
    }
}

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class SettingsViewModel
{
    private readonly DispatcherTimer _backupTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private CancellationTokenSource? _backupCancellation;
    private TaskCompletionSource? _operation;
    private string _messageKey = "";
    private object[] _messageArgs = [];
    [ObservableProperty] private bool _backupBusy;
    [ObservableProperty] private string _restoreFile = "";
    public event Action? MemoriesRestored;

    public string BackupFolder => string.IsNullOrWhiteSpace(Pref.BackupFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VoiceDiary", "Backups")
        : Pref.BackupFolder;

    public bool DailyBackup
    {
        get => Pref.DailyBackup;
        set
        {
            if (value == Pref.DailyBackup || BackupBusy) return;
            Pref.DailyBackup = value;
            if (!AppSettings.Save()) Pref.DailyBackup = !value;
            OnPropertyChanged();
            _ = RunIfDueAsync();
        }
    }

    public string LastBackup => Pref.LastBackupUtc is { } time
        ? string.Format(UiLanguage.Get("BackupLast"), PersianDate.Format(time.LocalDateTime))
        : UiLanguage.Get("BackupNever");

    public string BackupMessage => _messageKey.Length == 0 ? "" :
        string.Format(UiLanguage.Get(_messageKey), _messageArgs);

    public void LocalizeBackup()
    {
        OnPropertyChanged(nameof(LastBackup));
        OnPropertyChanged(nameof(BackupMessage));
    }

    private void ReportBackup(string key, params object[] args)
    {
        _messageKey = key;
        _messageArgs = args;
        OnPropertyChanged(nameof(BackupMessage));
    }

    public void SetBackupFolder(string path)
    {
        if (BackupBusy || path == BackupFolder) return;
        var old = (Pref.BackupFolder, Pref.LastBackupUtc);
        Pref.BackupFolder = path;
        Pref.LastBackupUtc = null;
        if (!AppSettings.Save()) (Pref.BackupFolder, Pref.LastBackupUtc) = old;
        OnPropertyChanged(nameof(BackupFolder));
        LocalizeBackup();
        ReportBackup("");
        _ = RunIfDueAsync();
    }

    public void StartBackups()
    {
        _backupTimer.Tick += (_, _) => _ = RunIfDueAsync();
        _backupTimer.Start();
        _ = RunIfDueAsync();
    }

    public Task StopBackupsAsync()
    {
        _backupTimer.Stop();
        _backupCancellation?.Cancel();
        return _operation?.Task ?? Task.CompletedTask;
    }

    private Task RunIfDueAsync() => DailyBackup && !BackupBusy &&
        Pref.LastBackupUtc?.LocalDateTime.Date != DateTime.Today ? BackupNowAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task BackupNowAsync() => RunOperationAsync(null);

    [RelayCommand]
    private Task RestoreBackupAsync() => RestoreFile.Length == 0 ? Task.CompletedTask : RunOperationAsync(RestoreFile);

    [RelayCommand]
    private void CancelBackup() => _backupCancellation?.Cancel();

    [RelayCommand]
    private void DismissRestore() => RestoreFile = "";

    private async Task RunOperationAsync(string? source)
    {
        if (BackupBusy) return;
        _operation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        _backupCancellation = cancellation;
        BackupBusy = true;
        try
        {
            if (source != null)
            {
                ReportBackup("BackupRestoring");
                var (added, skipped) = await TimelineStore.Shared.RestoreAsync(source, AppSettings.Folder,
                    AppSettings.AllFolders, cancellation.Token);
                RestoreFile = "";
                ReportBackup("BackupRestored", added, skipped);
                if (added > 0) MemoriesRestored?.Invoke();
                return;
            }
            ReportBackup("BackupWriting");
            var folder = BackupFolder;
            if (string.IsNullOrEmpty(Pref.BackupFolder)) Directory.CreateDirectory(folder);
            else if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var name = $"VoiceDiary-{stamp}.zip";
            var count = await TimelineStore.Shared.BackupAsync(Path.Combine(folder, name), cancellation.Token);
            if (count == 0) { ReportBackup("BackupEmpty"); return; }
            Pref.LastBackupUtc = DateTimeOffset.UtcNow;
            AppSettings.Save();
            OnPropertyChanged(nameof(LastBackup));
            ReportBackup("BackupSaved", count, name);
        }
        catch (OperationCanceledException) { ReportBackup("BackupCanceled"); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or EndOfStreamException)
        {
            ReportBackup(source == null ? "BackupLimit" : "BackupInvalid");
        }
        catch (Exception ex) { ReportBackup("BackupError", ex.Message); }
        finally
        {
            _backupCancellation = null;
            _operation.TrySetResult();
            _operation = null;
            BackupBusy = false;
        }
    }
}

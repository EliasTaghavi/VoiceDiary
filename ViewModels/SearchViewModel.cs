using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class SearchViewModel : ViewModelBase
{
    private readonly DiaryIndexService _index;
    private readonly DiaryAnswerService _answers;
    private readonly ArchiveService _archive = new();
    private CancellationTokenSource? _searchCts;
    private bool _isSyncing;

    public ObservableCollection<DiaryEntry> Results { get; } = new();

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _isAnswerEnabled = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _answerText = "";

    public void ClearResults()
    {
        _searchCts?.Cancel();
        Results.Clear();
        AnswerText = StatusText = "";
        IsBusy = false;
    }

    public SearchViewModel(DiaryIndexService index, OllamaService ollama)
    {
        _index = index;
        _answers = new DiaryAnswerService(ollama);
    }

    /// <summary>خاطرات جدید یا تغییرکرده را ایندکس می‌کند (هنگام ورود به تب جستجو صدا زده می‌شود).</summary>
    public async Task SyncIndexAsync()
    {
        if (_isSyncing) return;
        _isSyncing = true;

        try
        {
            var hidden = await TimelineStore.Shared.HiddenAsync();
            var entries = _archive.LoadEntries().Where(e=>!hidden.Contains(DiaryIndexService.KeyOf(e))).ToList();
            if (entries.Count == 0)
            {
                StatusText = "هنوز خاطره‌ای برای جستجو وجود ندارد.";
                return;
            }

            var progress = new Progress<(int Done, int Total)>(
                p => StatusText = $"در حال آماده‌سازی جستجو... ({p.Done} از {p.Total})");

            var ok = await _index.SyncAsync(entries, progress);
            StatusText = ok
                ? $"آماده جستجو ({entries.Count} خاطره)"
                : $"آماده‌سازی جستجو ناموفق بود:\n{_index.LastError}";
        }
        catch (Exception ex)
        {
            StatusText = $"آماده‌سازی جستجو ناموفق بود:\n{ex.Message}";
        }
        finally
        {
            _isSyncing = false;
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        var query = Query?.Trim();
        if (string.IsNullOrEmpty(query)) return;

        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        IsBusy = true;
        AnswerText = "";
        Results.Clear();
        StatusText = "در حال جستجو...";

        try
        {
            var hidden = await TimelineStore.Shared.HiddenAsync();
            var matches = await _index.SearchAsync(query, 10 + hidden.Count, ct);

            ct.ThrowIfCancellationRequested();
            var byKey = _archive.LoadEntries().ToDictionary(DiaryIndexService.KeyOf);
            var hits = matches.Where(h => !hidden.Contains(h.Key) && byKey.ContainsKey(h.Key)).Take(10).ToList();
            foreach (var hit in hits)
                if (byKey.TryGetValue(hit.Key, out var entry))
                    Results.Add(entry);

            StatusText = Results.Count == 0 ? "نتیجه‌ای پیدا نشد." : $"{Results.Count} نتیجه";
            if (!string.IsNullOrEmpty(_index.LastError))
                StatusText += $"\n{_index.LastError}";

            if (IsAnswerEnabled && hits.Count > 0)
            {
                AnswerText = "در حال تهیه پاسخ...";
                var answer = await _answers.AnswerAsync(query, hits, ct);
                AnswerText = answer ?? $"تهیه پاسخ ناموفق بود.\n{_answers.LastError}";
            }
        }
        catch (OperationCanceledException)
        {
            // جستجوی جدیدتری جایگزین این جستجو شده است
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}

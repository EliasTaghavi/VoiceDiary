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

    public ObservableCollection<SearchResult> Results { get; } = new();

    public bool HasResults => Results.Count > 0;
    public ObservableCollection<SearchResult> Sources { get; } = new();
    partial void OnIsAnswerEnabledChanged(bool value)
    {
        if (!value) { AnswerText = ""; Sources.Clear(); }
    }

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _isAnswerEnabled = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _answerText = "";

    public void ClearResults()
    {
        _searchCts?.Cancel();
        Results.Clear();
        Sources.Clear();
        AnswerText = StatusText = "";
        IsBusy = false;
    }

    public SearchViewModel(DiaryIndexService index, OllamaService ollama)
    {
        Results.CollectionChanged += (_,_) => OnPropertyChanged(nameof(HasResults));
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
                StatusText = UiLanguage.Get("NoSearch");
                return;
            }

            var progress = new Progress<(int Done, int Total)>(
                p => { if (!IsBusy && Results.Count == 0) StatusText = $"{UiLanguage.Get("Prepare")} ({p.Done} / {p.Total})"; });

            var ok = await _index.SyncAsync(entries, progress);
            if (IsBusy || Results.Count > 0) return;
            StatusText = ok
                ? $"{UiLanguage.Get("ReadySearch")} ({entries.Count})"
                : $"{UiLanguage.Get("IndexFail")}\n{_index.LastError}";
        }
        catch (Exception ex)
        {
            StatusText = $"{UiLanguage.Get("IndexFail")}\n{ex.Message}";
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
        Sources.Clear();
        StatusText = UiLanguage.Get("Searching");

        try
        {
            var period = SearchPeriod.Parse(query,DateTime.Today);
            var matches = period.Topic.Length == 0 ? new System.Collections.Generic.List<SearchHit>()
                : await _index.SearchAsync(period.Topic, 60, ct);
            var results = await TimelineStore.Shared.FindAsync(period,matches,ct);
            ct.ThrowIfCancellationRequested();
            foreach (var result in results) Results.Add(result);
            StatusText = results.Count == 0 ? UiLanguage.Get("NoHits") : "";
            if (!IsAnswerEnabled || results.Count == 0) return;
            var sources = results.Where(r=>!string.IsNullOrWhiteSpace(r.Hit.Content)).Take(period.Latest ? 1 : 5).ToList();
            if (sources.Count == 0) return;
            StatusText = UiLanguage.Get("Answering");
            var answer = await _answers.AnswerAsync(query,sources.Select(r=>r.Hit).ToList(),ct);
            ct.ThrowIfCancellationRequested();
            StatusText = "";
            if (!IsAnswerEnabled) return;
            if (string.IsNullOrWhiteSpace(answer)) { StatusText = UiLanguage.Get("NoAnswer"); return; }
            AnswerText = answer;
            foreach (var source in sources) Sources.Add(source);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) StatusText = ex.Message; }
        finally
        {
            if (!ct.IsCancellationRequested) IsBusy = false;
        }
    }
}

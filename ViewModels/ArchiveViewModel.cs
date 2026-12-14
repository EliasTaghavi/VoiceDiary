using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class ArchiveViewModel : ViewModelBase
{
    private const int Size = 20;
    private int _generation;
    private bool _more;
    private DateTime? _month;
    private string _filter = "";
    private Calendar _calendar = new PersianCalendar();
    public ObservableCollection<MemoryCard> Entries { get; } = new();
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _monthLabel = UiLanguage.Get("AllMonths");
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _favorites;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private bool _trash;
    partial void OnTrashChanged(bool value) => Refresh();
    partial void OnFavoritesChanged(bool value) => Refresh();

    public void Localize()
    {
        MonthLabel = _month is DateTime date ? PersianDate.MonthYear(date) : UiLanguage.Get("AllMonths");
        Status = UiLanguage.Translate(Status);
    }

    public void RefreshIfOpened() { if (_generation != 0) Refresh(); }

    public void Refresh()
    {
        if ((_calendar is GregorianCalendar) != AppSettings.Options.Gregorian)
        {
            _calendar = AppSettings.Options.Gregorian ? new GregorianCalendar() : new PersianCalendar();
            _month = null;
            MonthLabel = UiLanguage.Get("AllMonths");
        }
        _generation++;
        Entries.Clear();
        _more = true;
        Loading = false;
        _ = NextAsync();
    }

    [RelayCommand] private void Filter() { _filter = Query.Trim(); Refresh(); }
    [RelayCommand] private void Month(string direction)
    {
        var d = _month ?? DateTime.Today;
        var start = d.Date.AddDays(1 - _calendar.GetDayOfMonth(d));
        _month = direction == "all" ? null : _calendar.AddMonths(start, direction == "prev" ? -1 : 1);
        MonthLabel = _month is DateTime date ? PersianDate.MonthYear(date) : UiLanguage.Get("AllMonths");
        Refresh();
    }

    public async Task NextAsync()
    {
        if (!_more || Loading) return;
        var generation = _generation;
        Loading = true;
        Status = UiLanguage.Get("Loading");
        try
        {
            string Key(DateTime d) => d.ToString("yyyyMMdd",CultureInfo.InvariantCulture);
            var before = Entries.Count > 0 ? Entries[^1].Key : _month is DateTime d ? Key(_calendar.AddMonths(d,1)) : ":";
            var rows = await TimelineStore.Shared.PageAsync(Size+1,before,Favorites,_month is DateTime m ? Key(m) : "",_filter,Trash);
            if (generation != _generation) return;
            _more = rows.Count > Size;
            for (int i=0; i<Math.Min(Size,rows.Count); i++) Entries.Add(rows[i]);
            Status = Entries.Count == 0 ? UiLanguage.Get("NoMemory") : "";
        }
        catch (Exception ex) { if (generation == _generation) Status = ex.Message; }
        finally { if (generation == _generation) Loading = false; }
    }

    [RelayCommand] private async Task FavoriteAsync(MemoryCard item)
    {
        try
        {
            await TimelineStore.Shared.FavoriteAsync(item.Key);
            var index = Entries.IndexOf(item);
            if (index < 0) return;
            if (Favorites) { Entries.RemoveAt(index); if (Entries.Count < 5) Refresh(); }
            else Entries[index] = item with { Favorite = !item.Favorite };
        }
        catch (Exception ex) { Status = ex.Message; }
    }

    [RelayCommand] private void OpenFile(string? path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo(path!) { UseShellExecute = true });
            else Status = UiLanguage.Get("Missing");
        }
        catch (Exception ex) { Status = ex.Message; }
    }
}

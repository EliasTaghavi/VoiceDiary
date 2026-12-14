using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class WeatherViewModel : ViewModelBase
{
    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDiary", "weather.json");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private CancellationTokenSource? _active;
    private DateTimeOffset _retry;
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Enabled), nameof(Temperature), nameof(Description), nameof(LastUpdate))]
    private WeatherSnapshot? _snapshot;
    public bool Enabled => Snapshot != null && !AppSettings.Options.WeatherPaused;
    public bool Active
    {
        get => !AppSettings.Options.WeatherPaused && (Snapshot != null || _requested);
        set
        {
            if (value == Active) return;
            _requested = value;
            AppSettings.Options.WeatherPaused = !value;
            if (!value) { _active?.Cancel(); Message = ""; }
            AppSettings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Enabled));
            if (value) Check();
        }
    }
    private bool _requested;
    public string Temperature => Snapshot?.Text.Split('\n')[0] ?? "";
    public string Description => Snapshot?.Text.Split('\n')[^1] ?? "";
    public string LastUpdate => Snapshot == null ? "" : "آخرین دریافت " + PersianDate.Format(Snapshot.Received.LocalDateTime);

    public WeatherViewModel()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<WeatherSnapshot>(File.ReadAllText(_path))
                is { Place.City.Length: > 0, Text.Length: > 0, Icon.Length: > 0 } saved)
            {
                Snapshot = saved;
                City = saved.Place.City;
            }
        }
        catch (Exception) { Message = "اطلاعات هوا خوانده نشد. شهر را دوباره انتخاب کنید."; }
        _timer.Tick += (_, _) => Check();
    }

    public void Start() { _timer.Start(); Check(); }
    public void Stop() { _timer.Stop(); _active?.Cancel(); }
    private void Check()
    {
        var now = DateTimeOffset.UtcNow;
        if (!Busy && Enabled && Snapshot != null && now >= _retry && now - Snapshot.Received >= TimeSpan.FromMinutes(AppSettings.Options.WeatherMinutes))
            _ = RefreshAsync();
    }

    [RelayCommand] private Task RefreshAsync() => UpdateAsync(null);
    [RelayCommand] private Task LocateAsync() => UpdateAsync("");
    [RelayCommand] private Task SaveCityAsync()
    {
        if (!string.IsNullOrWhiteSpace(City)) return UpdateAsync(City.Trim());
        Message = "نام شهر را وارد کنید.";
        return Task.CompletedTask;
    }

    private async Task UpdateAsync(string? query)
    {
        if (Busy || (query == null && Snapshot == null)) return;
        using var request = new CancellationTokenSource();
        _active = request;
        Busy = true;
        Message = "در حال دریافت…";
        try
        {
            var place = query == null ? Snapshot!.Place : await WeatherService.ResolveAsync(query, request.Token);
            var fresh = await WeatherService.ReadAsync(place, request.Token);
            request.Token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(fresh));
            File.Move(_path + ".tmp", _path, true);
            if (query != null) Active = true;
            Snapshot = fresh;
            OnPropertyChanged(nameof(Active));
            if (query != null) City = place.City;
            _retry = default;
            Message = "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            Message = "دریافت یا ذخیره انجام نشد." + (Enabled ? " آخرین وضعیت قبلی نمایش داده می‌شود." : "");
            _retry = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally { Busy = false; _active = null; }
    }

    [RelayCommand] private void Disable()
    {
        _active?.Cancel();
        Active = false;
        Snapshot = null;
        City = Message = "";
        try { File.Delete(_path); File.Delete(_path + ".tmp"); }
        catch (Exception) { Message = "پاک کردن اطلاعات ذخیره‌شده ممکن نشد."; }
    }
}

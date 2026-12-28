using System;
using System.Diagnostics;
using System.Threading;
using System.Linq;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using VoiceDiary.Services;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class MainWindow
{
    private readonly Stopwatch _duration = new();
    private readonly float[] _samples = new float[62];

    private Button? _selected;
    private Process? _player;
    private Button? _playing;

    private void StartDashboard(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        _ = vm.ScanPendingAsync();
        _ = vm.RestoreQueueAsync();
        vm.SettingsViewModel.MemoriesRestored += () =>
        {
            vm.ArchiveViewModel.RefreshIfOpened();
            RefreshHome();
            _ = vm.RestoreQueueAsync();
        };
        vm.SettingsViewModel.StartBackups();
        var weather = vm.SettingsViewModel.Weather;
        weather.Start();
        vm.MetadataChanged += () => { if (Pages.Children[0].IsVisible) RefreshHome(); };
        _selected = HomeButton;
        HomeButton.Classes.Add("selected");
        for (int i = 0; i < _samples.Length; i++)
            Wave.Children.Add(new Border { Width = 4, Height = IdleHeight(i), CornerRadius = new CornerRadius(2),
                Background = Brushes.CornflowerBlue });
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        timer.Tick += (_, _) =>
        {
            if (vm.CaptureEnded) { _ = vm.CompleteRecordingAsync(); return; }
            if (!Pages.Children[0].IsVisible) return;
            if (vm.IsRecording)
            {
                var elapsed = _duration.Elapsed.ToString(@"hh\:mm\:ss");
                if (Clock.Text != elapsed) Clock.Text = elapsed;
                Array.Copy(_samples, 1, _samples, 0, _samples.Length - 1);
                _samples[^1] = vm.Level;
                for (int i = 0; i < _samples.Length; i++)
                    Wave.Children[i].Height = 4 + 82 * _samples[i];
            }
            if (Pages.Children[0].IsVisible && weather.Snapshot is { } data)
                Sky.Animate(data.Icon);
        };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); vm.StopQueue(); weather.Stop(); StopPlayer(); };
        vm.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(vm.IsRecording))
            {
                if (vm.IsRecording) { StopPlayer(); _duration.Start(); }
                else _duration.Stop();
            }
            if (change.PropertyName is "IsPaused" or "IsRecording" or "IsProcessing")
            {
                Mic.Background = vm.IsPaused ? Brushes.DarkOrange : vm.IsRecording ? Brushes.Crimson : Brushes.RoyalBlue;
                if (!vm.IsProcessing && !vm.IsRecording && !vm.IsManualSession)
                {
                    _duration.Reset();
                    Clock.Text = "00:00:00";
                    Array.Clear(_samples);
                    for (int i = 0; i < _samples.Length; i++) Wave.Children[i].Height = IdleHeight(i);
                    RefreshHome();
                }
            }
        };
        RefreshHome();

    }

    private static double IdleHeight(int i)
    {
        var x = Math.Min(i, 61 - i);
        return 5 + Math.Sin(x * 0.12) * Math.Sin(x * 0.12) * (12 + 42 * Math.Abs(Math.Sin(x * 0.68)));
    }

    private void Navigate(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } button || DataContext is not MainWindowViewModel vm) return;
        var index = int.Parse(tag);
        if (button.Parent is Grid) button = ArchiveButton;
        _selected?.Classes.Remove("selected");
        _selected = button;
        button.Classes.Add("selected");
        StopPlayer();
        for (int i = 0; i < Pages.Children.Count; i++) Pages.Children[i].IsVisible = i == index;
        switch (index)
        {
            case 0: RefreshHome(); break;
            case 1: vm.ArchiveViewModel.Refresh(); break;
            case 2: _ = vm.SearchViewModel.SyncIndexAsync(); break;
            case 3: vm.SetupViewModel.RefreshStatuses(); break;
            case 4: _ = vm.SettingsViewModel.LoadInputsAsync(); break;
        }
    }

    private int _homeVersion;
    private async void RefreshHome()
    {
        var name = AppSettings.DisplayName;
        Greeting.Text = AppSettings.UseEnglish ? (string.IsNullOrWhiteSpace(name) ? "Hello" : $"Hello, {name}") : (string.IsNullOrWhiteSpace(name) ? "سلام" : $"سلام، {name}");
        Today.Text = PersianDate.Date(DateTime.Now);
        var version = ++_homeVersion;
        RecentHeading.IsVisible = Recent.IsVisible = !AppSettings.Options.HideRecent;
        if (!Recent.IsVisible) return;
        try
        {
            var cards = await TimelineStore.Shared.PageAsync(3);
            if (version != _homeVersion) return;
            Recent.Children.Clear();
            foreach (var card in cards)
            {
                var entry = card.Entry;
                var title = card.DisplayTitle + "\n" + card.Date;
                var play = new Button { Content = "▶", Margin = new Thickness(12, 0) };
                play.Click += (_, _) => Play(play, entry.WavPath);
                var row = new DockPanel { Margin = new Thickness(0, 5) };
                DockPanel.SetDock(play, AppSettings.UseEnglish ? Dock.Left : Dock.Right);
                row.Children.Add(play);
                row.Children.Add(new TextBlock { Text = title, FlowDirection = AppSettings.UseEnglish ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                Recent.Children.Add(row);
            }
            if (Recent.Children.Count == 0) Recent.Children.Add(new TextBlock { Text = UiLanguage.Get("Empty"), FlowDirection = AppSettings.UseEnglish ? FlowDirection.LeftToRight : FlowDirection.RightToLeft });
        }
        catch (Exception ex) { if (version != _homeVersion) return; Recent.Children.Clear(); Recent.Children.Add(new TextBlock { Text = ex.Message }); }
    }

    private async void Play(Button button, string path)
    {
        if (DataContext is not MainWindowViewModel { IsRecording: false }) return;
        var same = button == _playing;
        StopPlayer();
        if (same) return;
        try
        {
            var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/afplay" : "ffplay");
            if (!OperatingSystem.IsMacOS()) { info.ArgumentList.Add("-nodisp"); info.ArgumentList.Add("-autoexit"); }
            info.ArgumentList.Add(path);
            using var process = Process.Start(info)!;
            _player = process;
            _playing = button;
            button.Content = "■";
            await process.WaitForExitAsync();
        }
        catch (Exception ex) { ToolTip.SetTip(button, ex.Message); }
        finally
        {
            if (_playing == button) { _playing = null; _player = null; button.Content = "▶"; }
        }
    }

    private void StopPlayer()
    {
        if (_player is { HasExited: false }) _player.Kill();
        if (_playing != null) _playing.Content = "▶";
        _playing = null;
        _player = null;
    }

}

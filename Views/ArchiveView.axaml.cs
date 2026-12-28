using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VoiceDiary.Services;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class ArchiveView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Stopwatch _elapsed = new();
    private Process? _player;
    private Button? _button;
    private Slider? _slider;
    private double _offset, _length;
    private bool _dragging;

    public ArchiveView()
    {
        InitializeComponent();
        Timeline.Loaded += (_, _) =>
        {
            var scroll = Timeline.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (scroll == null) return;
            scroll.ScrollChanged -= OnScroll;
            scroll.ScrollChanged += OnScroll;
        };
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Visual source && source.FindAncestorOfType<Slider>() != null) _dragging = true;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            _dragging = false;
            if (e.Source is Visual source && source.FindAncestorOfType<Slider>() is Slider slider && slider == _slider && _player != null)
                Start(slider, _button!);
        }, RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) =>
        {
            if (_player == null || _player.HasExited || !ReferenceEquals(_button?.DataContext, _current))
            {
                if (_slider != null && !_dragging) _slider.Value = 0;
                Stop();
                return;
            }
            if (!_dragging) _slider!.Value = Math.Min(100,100 * (_offset + _elapsed.Elapsed.TotalSeconds) / _length);
        };
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && !IsVisible) Stop(); };
        DetachedFromVisualTree += (_, _) => Stop();
    }

    private void OnScroll(object? sender, ScrollChangedEventArgs args)
    {
        if (sender is ScrollViewer v && v.Viewport.Height > 0 &&
            v.Extent.Height - v.Offset.Y - v.Viewport.Height < v.Viewport.Height * 1.5 &&
            DataContext is ArchiveViewModel vm && vm.Entries.Count > 0)
            _ = vm.NextAsync();
    }

    private void ResetPosition(object? sender, EventArgs e)
    {
        if (sender is Slider slider) slider.Value = 0;
    }

    private MemoryCard? _current;
    private void Stop()
    {
        _timer.Stop();
        if (_player is { HasExited: false }) _player.Kill();
        _player?.Dispose();
        _player = null;
        if (_button != null) _button.Classes.Remove("playing");
        _button = null;
    }

    private void OpenDetails(object? sender, PointerPressedEventArgs e) => Edit(sender,e);
    private async void Edit(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: MemoryCard card } || DataContext is not ArchiveViewModel vm ||
            TopLevel.GetTopLevel(this) is not Window owner) return;
        Stop();
        try
        {
            var data = await TimelineStore.Shared.DetailsAsync(card.Key);
            if (await new MemoryEditor(card,data,vm.Trash).ShowDialog<bool>(owner))
            {
                vm.Refresh();
                if (owner.DataContext is MainWindowViewModel main)
                    main.SearchViewModel.ClearResults();
            }
        }
        catch (Exception ex) { vm.Status = ex.Message; }
    }

    private void OpenSource(object? sender, RoutedEventArgs e)
    {
        if (sender is Button b && DataContext is ArchiveViewModel vm) vm.OpenFileCommand.Execute(b.Tag);
    }

    private void PlayAudio(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Parent is not Grid grid) return;
        if (_button == button) { Stop(); return; }
        Start(grid.Children.OfType<Slider>().Single(), button);
    }

    private void Start(Slider slider, Button button)
    {
        Stop();
        if (button.DataContext is not MemoryCard card) return;
        try
        {
            _length = Math.Max(.01,TimelineStore.AudioDuration(card.Entry.WavPath).TotalSeconds);
            if (slider.Value >= 100) slider.Value = 0;
            _offset = _length * slider.Value / 100;
            var exe = new[]{"/opt/homebrew/bin/ffplay","/usr/local/bin/ffplay"}.FirstOrDefault(File.Exists) ?? "ffplay";
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[]{"-loglevel","error","-nodisp","-autoexit","-ss",_offset.ToString(CultureInfo.InvariantCulture),card.Entry.WavPath})
                info.ArgumentList.Add(arg);
            _player = Process.Start(info)!;
            _current = card;
            _slider = slider;
            _button = button;
            button.Classes.Add("playing");
            _elapsed.Restart();
            _timer.Start();
        }
        catch (Exception ex) { if (DataContext is ArchiveViewModel vm) vm.Status = ex.Message; }
    }
}

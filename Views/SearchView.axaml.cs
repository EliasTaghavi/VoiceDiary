using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using VoiceDiary.Services;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class SearchView : UserControl
{
    private Process? _player;
    private Button? _playing;
    public SearchView()
    {
        InitializeComponent();
        QueryBox.AddHandler(KeyDownEvent, OnQueryKeyDown, RoutingStrategies.Tunnel);
        PropertyChanged += (_,e) => { if (e.Property == IsVisibleProperty && !IsVisible) Stop(); };
        DetachedFromVisualTree += (_,_) => Stop();
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not SearchViewModel vm) return;
        if (vm.SearchCommand.CanExecute(null)) vm.SearchCommand.Execute(null);
        e.Handled = true;
    }

    private void Highlight(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock block || block.DataContext is not SearchResult result) return;
        var runs = block.Inlines ??= new InlineCollection();
        runs.Clear();
        var text = result.Excerpt;
        int pos = 0;
        if (result.Terms.Length > 0)
        {
            var pattern = string.Join("|",result.Terms.OrderByDescending(t=>t.Length).Select(Regex.Escape));
            foreach (Match match in Regex.Matches(text,pattern,RegexOptions.IgnoreCase))
            {
                runs.Add(new Run(text[pos..match.Index]));
                runs.Add(new Run(match.Value) { Background = new SolidColorBrush(Color.Parse("#426CA8FF")) });
                pos = match.Index + match.Length;
            }
        }
        runs.Add(new Run(text[pos..]));
    }

    private async void CopyAnswer(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SearchViewModel vm || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(vm.AnswerText); vm.StatusText = UiLanguage.Get("Copied"); }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }

    private void ReadResult(object? sender, PointerPressedEventArgs e) => Details(sender,e);
    private async void Details(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: SearchResult result } || TopLevel.GetTopLevel(this) is not Window owner ||
            DataContext is not SearchViewModel vm) return;
        Stop();
        try
        {
            var data = await TimelineStore.Shared.DetailsAsync(result.Card.Key);
            if (await new MemoryEditor(result.Card,data,false).ShowDialog<bool>(owner))
            {
                vm.ClearResults();
                await vm.SyncIndexAsync();
            }
        }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }

    private void Stop()
    {
        if (_player is { HasExited: false }) _player.Kill();
        if (_playing?.Content is PathIcon icon) icon.Data = Geometry.Parse("M1 0 L16 9 L1 18 Z");
        _player = null;
        _playing = null;
    }

    private async void Play(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button {DataContext: SearchResult result,Content: PathIcon icon} button || DataContext is not SearchViewModel vm) return;
        var same = _playing == button;
        Stop();
        if (same) return;
        try
        {
            var exe = OperatingSystem.IsMacOS() ? "/usr/bin/afplay" :
                new[]{"/usr/local/bin/ffplay","/usr/bin/ffplay"}.FirstOrDefault(File.Exists) ?? "ffplay";
            var info = new ProcessStartInfo(exe);
            if (!OperatingSystem.IsMacOS()) { info.ArgumentList.Add("-nodisp"); info.ArgumentList.Add("-autoexit"); }
            info.ArgumentList.Add(result.Card.Entry.WavPath);
            using var player = Process.Start(info)!;
            _playing = button;
            _player = player;
            icon.Data = Geometry.Parse("M0 0 H16 V16 H0 Z");
            await player.WaitForExitAsync();
            if (_player == player) Stop();
        }
        catch (Exception ex) { vm.StatusText = ex.Message; }
    }
}

using System;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using VoiceDiary.Services;
using Avalonia.Controls;
using Avalonia.Input;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var english = AppSettings.UseEnglish;
        Slogan.Text = english
            ? "A lifetime of memories.\nPrivately remembered by AI."
            : "یک عمر خاطره\nدر حافظه خصوصی هوش مصنوعی";
        Credit.Text = english ? "Made in Iran with" : "ساخته شده در ایران با";
        if (!english)
            Credit.Parent!.SetValue(FlowDirectionProperty, FlowDirection.RightToLeft);

        ApplyLanguage();
        UiLanguage.Changed += ApplyLanguage;
        Closed += (_,_) => UiLanguage.Changed -= ApplyLanguage;
        Opened += ShowIntro;
        Opened += StartDashboard;
        Closing += async (_, e) =>
        {
            if (DataContext is not MainWindowViewModel vm) return;
            if (vm.Saving) { e.Cancel = true; return; }
            if (vm.SettingsViewModel.BackupBusy)
            {
                e.Cancel = true;
                await vm.SettingsViewModel.StopBackupsAsync();
                Dispatcher.UIThread.Post(() => Close());
                return;
            }
            if (!vm.IsRecording && !vm.IsManualSession)
            {
                _ = vm.SettingsViewModel.StopBackupsAsync();
                return;
            }
            e.Cancel = true;
            if (await vm.CompleteRecordingAsync(closing: true)) Dispatcher.UIThread.Post(() => Close());
        };
    }

    private void ApplyLanguage()
    {
        var en = AppSettings.UseEnglish;
        RootTabs.ColumnDefinitions = new ColumnDefinitions(en ? "200,*" : "*,200");
        Grid.SetColumn(NavigationPane,en ? 0 : 1);
        Grid.SetColumn(Pages,en ? 1 : 0);
        if (DataContext is not MainWindowViewModel vm) return;
        vm.Localize();
        vm.ArchiveViewModel.Localize();
        vm.ArchiveViewModel.RefreshIfOpened();
        vm.SearchViewModel.StatusText = UiLanguage.Translate(vm.SearchViewModel.StatusText);
        vm.SetupViewModel.Localize();
        RefreshHome();
    }

    private void ShowIntro(object? sender, EventArgs args)
    {
        Opened -= ShowIntro;
        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) =>
        {
            var ms = elapsed.Elapsed.TotalMilliseconds;
            Brand.Opacity = Math.Clamp(ms / 300, 0, 1);
            Slogan.Opacity = Math.Clamp((ms - 300) / 300, 0, 1);
            if (ms < 850) return;
            RootTabs.IsEnabled = true;
            Splash.Opacity = Math.Clamp((1100 - ms) / 250, 0, 1);
            if (ms < 1100) return;
            timer.Stop();
            Splash.IsVisible = false;
        };
        timer.Start();
    }

    private void OnRecordPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (DataContext is MainWindowViewModel vm && vm.CanHoldRecord && !vm.IsRecording)
        {
            vm.StartRecordingCommand.Execute(null);
            if (vm.IsRecording && sender is Control control) e.Pointer.Capture(control);
            e.Handled = true;
        }
    }

    private void OnRecordReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.StopRecordingCommand.Execute(null);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnRecordCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.StopRecordingCommand.Execute(null);
    }

}

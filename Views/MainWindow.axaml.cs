using Avalonia.Controls;
using Avalonia.Input;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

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

    private void OnTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged کنترل‌های داخلی (مثل ComboBox) هم تا اینجا بالا می‌آید؛ فقط تعویض تب را می‌خواهیم
        if (!ReferenceEquals(e.Source, sender)) return;
        if (sender is not TabControl tabs || DataContext is not MainWindowViewModel vm) return;

        switch ((tabs.SelectedItem as TabItem)?.Tag as string)
        {
            case "archive":
                vm.ArchiveViewModel.Refresh();
                break;
            case "search":
                _ = vm.SearchViewModel.SyncIndexAsync();
                break;
            case "setup":
                vm.SetupViewModel.RefreshStatuses();
                break;
        }
    }
}

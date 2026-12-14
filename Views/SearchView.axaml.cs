using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class SearchView : UserControl
{
    public SearchView()
    {
        InitializeComponent();

        // Enter داخل کادر جستجو، جستجو را اجرا می‌کند (Tunnel تا TextBox آن را مصرف نکند)
        this.FindControl<TextBox>("QueryBox")?.AddHandler(KeyDownEvent, OnQueryKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not SearchViewModel vm) return;

        vm.SearchCommand.Execute(null);
        e.Handled = true;
    }
}

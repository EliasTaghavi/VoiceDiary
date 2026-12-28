using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using VoiceDiary.Models;
using VoiceDiary.Services;
using VoiceDiary.ViewModels;

namespace VoiceDiary.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        MarkTheme();
    }

    private void MarkTheme()
    {
        foreach (Button b in Themes.Children)
            b.Classes.Set("chosen",b.Tag?.ToString()==AppSettings.ThemeMode.ToString());
    }

    private void ChooseTheme(object? sender,RoutedEventArgs e)
    {
        if(sender is not Button b || !Enum.TryParse<ThemeMode>(b.Tag?.ToString(),out var mode)) return;
        AppSettings.ThemeMode=mode;
        ThemeService.Apply(mode);
        MarkTheme();
    }

    private void ToggleWeather(object? sender,RoutedEventArgs e)
    {
        e.Handled=true;
        if (DataContext is SettingsViewModel vm && vm.Weather.Snapshot==null) WeatherPanel.IsExpanded=true;
    }

    private async void ChooseFolder(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not SettingsViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var folders=await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{AllowMultiple=false});
            if(folders.Count>0 && folders[0].TryGetLocalPath() is string path)
                vm.SelectFolder(Path.Combine(path,"VoiceDiary","Recordings"));
        }
        catch(Exception ex) { vm.Notice=ex.Message; }
    }

    private async void ChooseBackupFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { AllowMultiple = false, Title = UiLanguage.Get("BackupChoose") });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path) vm.SetBackupFolder(path);
        }
        catch (Exception ex) { vm.Notice = ex.Message; }
    }

    private async void ChooseBackupFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiLanguage.Get("BackupSelect"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("VoiceDiary ZIP") { Patterns = ["*.zip"] }]
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is string path) vm.RestoreFile = path;
        }
        catch (Exception ex) { vm.Notice = ex.Message; }
    }

    private void OpenFolder(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not SettingsViewModel vm) return;
        try
        {
            Directory.CreateDirectory(vm.Folder);
            Process.Start(new ProcessStartInfo(vm.Folder){UseShellExecute=true});
        }
        catch(Exception ex) { vm.Notice=ex.Message; }
    }

    private void ResetFolder(object? sender,RoutedEventArgs e)
    {
        if(DataContext is SettingsViewModel vm) vm.SelectFolder(AppSettings.DefaultFolder);
    }
}

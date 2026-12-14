using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    public ObservableCollection<ThemeOption> ThemeOptions { get; } = new(new[]
    {
        new ThemeOption("روشن", ThemeMode.Light),
        new ThemeOption("تاریک", ThemeMode.Dark),
        new ThemeOption("بر اساس سیستم‌عامل", ThemeMode.System),
    });

    [ObservableProperty] private ThemeOption _selectedTheme;

    public SettingsViewModel()
    {
        _selectedTheme = ThemeOptions.FirstOrDefault(t => t.Mode == AppSettings.ThemeMode) ?? ThemeOptions[2];
    }

    partial void OnSelectedThemeChanged(ThemeOption value)
    {
        AppSettings.ThemeMode = value.Mode;
        ThemeService.Apply(value.Mode);
    }
}
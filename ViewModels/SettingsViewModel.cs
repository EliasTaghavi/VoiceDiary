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

    [ObservableProperty]
    private int _languageIndex = AppSettings.UseEnglish ? 1 : 0;

    partial void OnLanguageIndexChanged(int value)
    {
        if (value is 0 or 1) AppSettings.UseEnglish = value == 1;
    }

    public string DisplayName { get => AppSettings.DisplayName; set => AppSettings.DisplayName = value ?? ""; }

    public WeatherViewModel Weather { get; } = new();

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
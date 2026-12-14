using Avalonia;
using Avalonia.Styling;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public static class ThemeService
{
    public static void Apply(ThemeMode mode)
    {
        var variant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default, // پیروی از تنظیمات سیستم‌عامل
        };

        if (Application.Current is not null)
            Application.Current.RequestedThemeVariant = variant;
    }
}
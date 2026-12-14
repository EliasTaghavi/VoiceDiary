using System;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;

namespace VoiceDiary.Services;

public static class UiLanguage
{
    private static Dictionary<string,string> Load(string lang)
    {
        using var stream = typeof(UiLanguage).Assembly.GetManifestResourceStream($"VoiceDiary.{lang}.json")
            ?? throw new InvalidOperationException(lang);
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    }

    private static readonly Dictionary<string,string> Persian = Load("fa"), English = Load("en");
    public static string Get(string key) => (AppSettings.UseEnglish ? English : Persian)[key];
    public static string Translate(string value)
    {
        foreach (var pair in Persian)
            if (value == pair.Value || value == English[pair.Key]) return Get(pair.Key);
        return value;
    }

    public static event Action? Changed;
    public static void Apply()
    {
        if (Application.Current is not { } app) return;
        foreach (var key in Persian.Keys) app.Resources["UI."+key] = Get(key);
        app.Resources["UI.Align"] = AppSettings.UseEnglish ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;
        app.Resources["UI.Direction"] = AppSettings.UseEnglish ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        app.Resources["UI.Font"] = new FontFamily(AppSettings.UseEnglish
            ? "avares://Avalonia.Fonts.Inter/Assets#Inter" : "avares://Voicediary/Assets/Fonts#Vazirmatn");
        Changed?.Invoke();
    }
}

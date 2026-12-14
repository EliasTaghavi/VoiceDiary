using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public static class AppSettings
{
    private static readonly string Docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static readonly string ModelsDirectory = Path.Combine(Docs, "VoiceDiary", "Models");

    private static readonly string SettingsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDiary", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string _whisperModelPath = Path.Combine(ModelsDirectory, "ggml-large-v3-turbo.bin");
    private static string _ollamaModelName = "gemma4:e4b-it-qat";
    private static string _embeddingModelName = "bge-m3";
    private static ThemeMode _themeMode = ThemeMode.System;

    public static string WhisperModelPath
    {
        get => _whisperModelPath;
        set { _whisperModelPath = value; Save(); }
    }

    public static string OllamaModelName
    {
        get => _ollamaModelName;
        set { _ollamaModelName = value; Save(); }
    }

    public static string EmbeddingModelName
    {
        get => _embeddingModelName;
        set { _embeddingModelName = value; Save(); }
    }

    private static string _displayName = "";
    public static string DisplayName
    {
        get => _displayName;
        set { _displayName = value; Save(); }
    }

    private static bool _useEnglish;
    public static bool UseEnglish
    {
        get => _useEnglish;
        set { _useEnglish = value; Save(); }
    }

    public static ThemeMode ThemeMode
    {
        get => _themeMode;
        set { _themeMode = value; Save(); }
    }

    /// <summary>یک‌بار در شروع برنامه (قبل از ساخت ViewModelها) صدا زده شود.</summary>
    public static void Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath)) return;

            var data = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(SettingsFilePath), JsonOptions);
            if (data is null) return;

            if (!string.IsNullOrWhiteSpace(data.WhisperModelPath)) _whisperModelPath = data.WhisperModelPath;
            if (!string.IsNullOrWhiteSpace(data.OllamaModelName)) _ollamaModelName = data.OllamaModelName;
            if (!string.IsNullOrWhiteSpace(data.EmbeddingModelName)) _embeddingModelName = data.EmbeddingModelName;
            _displayName = data.DisplayName ?? "";
            _useEnglish = data.UseEnglish;
            if (data.ThemeMode is { } theme) _themeMode = theme;
        }
        catch
        {
            // فایل خراب یا ناخوانا: با مقادیر پیش‌فرض ادامه می‌دهیم
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath)!);

            var data = new SettingsData
            {
                WhisperModelPath = _whisperModelPath,
                OllamaModelName = _ollamaModelName,
                EmbeddingModelName = _embeddingModelName,
                ThemeMode = _themeMode,
                DisplayName = _displayName,
                UseEnglish = _useEnglish,
            };

            var tempPath = SettingsFilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(data, JsonOptions));
            File.Move(tempPath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            // ذخیره‌سازی best-effort است؛ خطا نباید برنامه را از کار بیندازد
        }
    }

    private sealed class SettingsData
    {
        public string? WhisperModelPath { get; set; }
        public string? OllamaModelName { get; set; }
        public string? EmbeddingModelName { get; set; }
        public string? DisplayName { get; set; }
        public bool UseEnglish { get; set; }
        public ThemeMode? ThemeMode { get; set; }
    }
}

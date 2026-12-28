using System;
using System.IO;
using System.Linq;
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

    private static string _whisperModelPath = Path.Combine(ModelsDirectory,
        !File.Exists(Path.Combine(ModelsDirectory, "ggml-large-v3-turbo.bin")) &&
        File.Exists(Path.Combine(ModelsDirectory, "ggml-large-v3.bin"))
            ? "ggml-large-v3.bin" : "ggml-large-v3-turbo.bin");
    private static string _ollamaModelName = "gemma4:e4b-it-qat";
    private static string _embeddingModelName = "bge-m3";
    private static ThemeMode _themeMode = ThemeMode.System;

    public static event Action<bool>? Saved;
    public static Preferences Options { get; private set; } = new();
    public static string DefaultFolder => Path.Combine(Docs,"VoiceDiary","Recordings");
    public static string Folder => Options.Folders.LastOrDefault() ?? DefaultFolder;
    public static string[] AllFolders => Options.Folders.Prepend(DefaultFolder).Distinct().ToArray();

    public sealed class Preferences
    {
        public string[] Folders { get; set; } = [];
        public bool DailyBackup { get; set; }
        public string BackupFolder { get; set; } = "";
        public DateTimeOffset? LastBackupUtc { get; set; }
        public bool Gregorian { get; set; }
        public bool EnhanceVoice { get; set; }
        public bool UseVad { get; set; } = true;
        public string Speech { get; set; } = "fa";
        private int _sampleRate = 48000;
        public int SampleRate
        {
            get => _sampleRate;
            set => _sampleRate = value is 16000 or 32000 or 48000 ? value : 48000;
        }
        public string Microphone { get; set; } = "";
        public int WeatherMinutes { get; set; } = 60;
        public bool WeatherPaused { get; set; }
        public bool HideRecent { get; set; }
        public bool SkipWeatherHistory { get; set; }
    }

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
            Options = data.Preferences ?? new();
            Options.Folders ??= [];
            _displayName = data.DisplayName ?? "";
            _useEnglish = data.UseEnglish;
            if (data.ThemeMode is { } theme) _themeMode = theme;
        }
        catch
        {
            // فایل خراب یا ناخوانا: با مقادیر پیش‌فرض ادامه می‌دهیم
        }
    }

    public static bool Save()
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
                Preferences = Options,
                DisplayName = _displayName,
                UseEnglish = _useEnglish,
            };

            var tempPath = SettingsFilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(data, JsonOptions));
            File.Move(tempPath, SettingsFilePath, overwrite: true);
        }
        catch
        {
            Saved?.Invoke(false);
            return false;
        }
        Saved?.Invoke(true);
        return true;
    }

    private sealed class SettingsData
    {
        public Preferences? Preferences { get; set; }
        public string? WhisperModelPath { get; set; }
        public string? OllamaModelName { get; set; }
        public string? EmbeddingModelName { get; set; }
        public string? DisplayName { get; set; }
        public bool UseEnglish { get; set; }
        public ThemeMode? ThemeMode { get; set; }
    }
}

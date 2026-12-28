using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

// Keep item identities stable so changing language does not clear a selection.
public sealed class SettingsChoice(Func<string> label) : ViewModelBase
{
    public string Label => label();
    public void Localize() => OnPropertyChanged(nameof(Label));
}

public partial class SettingsViewModel : ViewModelBase
{
    private static AppSettings.Preferences Pref => AppSettings.Options;
    public WeatherViewModel Weather { get; } = new();
    public string Folder => AppSettings.Folder;
    public string DisplayName { get => AppSettings.DisplayName; set => AppSettings.DisplayName = value ?? ""; }
    public bool HideRecent { get=>Pref.HideRecent; set { Pref.HideRecent=value; AppSettings.Save(); } }
    public bool SkipHistory { get=>Pref.SkipWeatherHistory; set { Pref.SkipWeatherHistory=value; AppSettings.Save(); } }
    public bool EnhanceVoice
    {
        get => Pref.EnhanceVoice;
        set { Pref.EnhanceVoice = value; AppSettings.Save(); }
    }
    public bool UseVad
    {
        get => Pref.UseVad;
        set { Pref.UseVad = value; AppSettings.Save(); }
    }
    public bool VadInstalled => File.Exists(TranscriptionService.VadPath);
    [ObservableProperty] private string _vadMessage = "";

    [RelayCommand]
    private async Task InstallVadAsync()
    {
        if (VadInstalled) return;
        VadMessage = UiLanguage.Get("Downloading");
        var dest = TranscriptionService.VadPath;
        var temp = dest + ".download";
        try
        {
            await new SystemSetupService().DownloadFileAsync(
                "https://huggingface.co/ggml-org/whisper-vad/resolve/main/ggml-silero-v6.2.0.bin",
                temp, new Progress<int>(), default);
            var hash = System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(temp));
            if (Convert.ToHexString(hash) != "2AA269B785EEB53A82983A20501DDF7C1D9C48E33AB63A41391AC6C9F7FB6987")
                throw new InvalidDataException(UiLanguage.Get("Incomplete"));
            File.Move(temp, dest);
            OnPropertyChanged(nameof(VadInstalled));
            VadMessage = "";
        }
        catch (Exception ex) { VadMessage = ex.Message; }
    }

    private static readonly int[] Rates = [48000, 32000, 16000];
    public SettingsChoice[] QualityOptions { get; } =
        [new(() => UiLanguage.Get("QualityMax")), new(() => UiLanguage.Get("QualityMedium")),
         new(() => UiLanguage.Get("QualityCompact"))];
    public int QualityIndex
    {
        get => Array.IndexOf(Rates, Pref.SampleRate);
        set
        {
            if (value < 0 || value >= Rates.Length || value == QualityIndex) return;
            Pref.SampleRate = Rates[value];
            AppSettings.Save();
            OnPropertyChanged();
        }
    }
    public SettingsChoice[] SpeechOptions { get; } =
        [new(() => "فارسی"), new(() => "English"), new(() => UiLanguage.Get("Auto"))];
    public SettingsChoice[] CalendarOptions { get; } =
        [new(() => UiLanguage.Get("Persian")), new(() => UiLanguage.Get("Gregorian"))];
    public SettingsChoice[] Intervals { get; } =
    [
        new(() => AppSettings.UseEnglish ? "30 minutes" : "۳۰ دقیقه"),
        new(() => AppSettings.UseEnglish ? "1 hour" : "۱ ساعت"),
        new(() => AppSettings.UseEnglish ? "3 hours" : "۳ ساعت"),
        new(() => AppSettings.UseEnglish ? "6 hours" : "۶ ساعت")
    ];
    private static readonly int[] Minutes = [30,60,180,360];
    public int Interval
    {
        get => Array.IndexOf(Minutes, Pref.WeatherMinutes);
        set
        {
            if (value < 0 || value >= Minutes.Length || value == Interval) return;
            Pref.WeatherMinutes = Minutes[value];
            AppSettings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IntervalLabel));
        }
    }
    public int Speech
    {
        get => Pref.Speech switch { "en" => 1, "auto" => 2, _ => 0 };
        set
        {
            if (value is < 0 or > 2 || value == Speech) return;
            Pref.Speech = value switch { 1 => "en", 2 => "auto", _ => "fa" };
            AppSettings.Save();
            OnPropertyChanged();
        }
    }
    public int Calendar
    {
        get => Pref.Gregorian ? 1 : 0;
        set
        {
            if (value is not (0 or 1) || value == Calendar) return;
            Pref.Gregorian = value == 1;
            AppSettings.Save();
            OnPropertyChanged();
            LocalizeBackup();
        }
    }
    [ObservableProperty] private int _languageIndex = AppSettings.UseEnglish ? 1 : 0;
    [ObservableProperty] private string _saveStatus = AppSettings.UseEnglish ? "Autosave" : "ذخیره خودکار";
    [ObservableProperty] private string _notice = "";
    [ObservableProperty] private string[] _inputs = [UiLanguage.Get("Default")];
    [ObservableProperty] private int _input;
    private bool _listing;

    public SettingsViewModel()
    {
        AppSettings.Saved += ok=>SaveStatus=ok ? (AppSettings.UseEnglish ? "Autosave" : "ذخیره خودکار") : UiLanguage.Get("SaveError");
        _ = LoadInputsAsync();
    }

    public async Task LoadInputsAsync()
    {
        if (_listing) return;
        _listing=true;
        try
        {
            var devices = await AudioInputs.ListAsync();
            Inputs = devices.Prepend(UiLanguage.Get("Default")).ToArray();
            Input = Math.Max(0,Array.IndexOf(Inputs,Pref.Microphone));
            if (Input==0 && Pref.Microphone!="") Notice=UiLanguage.Get("MicMissing");
        }
        catch(Exception) { Notice=UiLanguage.Get("MicError"); }
        finally { _listing=false; }
    }
    partial void OnInputChanged(int value)
    {
        if (_listing || value<0 || value>=Inputs.Length) return;
        Pref.Microphone=value==0 ? "" : Inputs[value];
        AppSettings.Save();
    }
    partial void OnLanguageIndexChanged(int value) { if (value is 0 or 1)
        {
            AppSettings.UseEnglish=value==1;
            UiLanguage.Apply();
            Notice=UiLanguage.Translate(Notice);
            VadMessage=UiLanguage.Translate(VadMessage);
            Weather.Localize();
            LocalizeBackup();
            foreach (var choice in CalendarOptions.Concat(QualityOptions).Concat(SpeechOptions).Concat(Intervals)) choice.Localize();
            OnPropertyChanged(nameof(IntervalLabel));
            _ = LoadInputsAsync();
            SaveStatus=AppSettings.UseEnglish ? "Autosave" : "ذخیره خودکار";
        } }
    public string IntervalLabel => Interval==1 ? UiLanguage.Get("Hourly") : UiLanguage.Get("Every")+Intervals[Math.Max(0,Interval)].Label;

    public void SelectFolder(string path)
    {
        var prior=Pref.Folders;
        try
        {
            Directory.CreateDirectory(path);
            using (new FileStream(Path.Combine(path,Path.GetRandomFileName()),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {}
            Pref.Folders=prior.Where(x=>x!=path).Append(path).ToArray();
            if(!AppSettings.Save()) { Pref.Folders=prior; return; }
            OnPropertyChanged(nameof(Folder));
            Notice=UiLanguage.Get("NewFolder");
        }
        catch(Exception ex) { Notice=ex.Message; }
    }
}

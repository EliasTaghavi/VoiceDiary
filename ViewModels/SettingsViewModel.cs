using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private static AppSettings.Preferences Pref => AppSettings.Options;
    public WeatherViewModel Weather { get; } = new();
    public string Folder => AppSettings.Folder;
    public string DisplayName { get => AppSettings.DisplayName; set => AppSettings.DisplayName = value ?? ""; }
    public bool HideRecent { get=>Pref.HideRecent; set { Pref.HideRecent=value; AppSettings.Save(); } }
    public bool SkipHistory { get=>Pref.SkipWeatherHistory; set { Pref.SkipWeatherHistory=value; AppSettings.Save(); } }
    public string[] SpeechOptions => ["فارسی","English",UiLanguage.Get("Auto")];
    public string[] Intervals => AppSettings.UseEnglish ? ["30 minutes","1 hour","3 hours","6 hours"] : ["۳۰ دقیقه","۱ ساعت","۳ ساعت","۶ ساعت"];
    private static readonly int[] Minutes = [30,60,180,360];
    [ObservableProperty] private int _interval = Array.IndexOf(Minutes,Pref.WeatherMinutes);
    [ObservableProperty] private int _speech = Pref.Speech switch { "en"=>1,"auto"=>2,_=>0 };
    [ObservableProperty] private int _calendar = Pref.Gregorian ? 1 : 0;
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
            Weather.Localize();
            OnPropertyChanged(nameof(SpeechOptions));
            OnPropertyChanged(nameof(Speech));
            OnPropertyChanged(nameof(Intervals));
            OnPropertyChanged(nameof(Interval));
            OnPropertyChanged(nameof(IntervalLabel));
            _ = LoadInputsAsync();
            SaveStatus=AppSettings.UseEnglish ? "Autosave" : "ذخیره خودکار";
        } }
    partial void OnCalendarChanged(int value)
    {
        if (value is not (0 or 1)) return;
        Pref.Gregorian=value==1;
        AppSettings.Save();
    }
    partial void OnSpeechChanged(int value)
    {
        if(value<0) return;
        Pref.Speech=value switch {1=>"en",2=>"auto",_=>"fa"};
        AppSettings.Save();
    }
    partial void OnIntervalChanged(int value)
    {
        if(value<0 || value>=Minutes.Length) return;
        Pref.WeatherMinutes=Minutes[value];
        AppSettings.Save();
        OnPropertyChanged(nameof(IntervalLabel));
    }
    public string IntervalLabel => Interval==1 ? UiLanguage.Get("Hourly") : UiLanguage.Get("Every")+Intervals[Math.Max(0,Interval)];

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

using System.Net.Http;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;

public record ModelChoice(string Name,string Id,string Size,bool Installed,bool Recommended=false);

public partial class ModelRow : ViewModelBase
{
    public int Kind { get; }
    public string Title => UiLanguage.Get(Kind switch {0=>"SpeechToText",1=>"Languagemodel",_=>"Semanticsearch"});
    public string Engine { get; }
    public Geometry Icon { get; }
    public IBrush Tint { get; }
    public IBrush Color { get; }
    public SetupViewModel Owner { get; }
    public ModelRow(SetupViewModel owner,int kind,string title,string engine,string icon,string tint,string color)
    {
        Owner=owner; Kind=kind;  Engine=engine; Icon=Geometry.Parse(icon); Tint=Brush.Parse(tint); Color=Brush.Parse(color);
    }
    [ObservableProperty] private ModelChoice[] _options = [];
    [ObservableProperty] private ModelChoice? _selected;
    [ObservableProperty] private bool _ready;
    [ObservableProperty] private string _caption = "";
    [ObservableProperty] private string _action = "";
    [ObservableProperty] private bool _canApply;
    public string Active => Kind switch {0=>AppSettings.WhisperModelPath,1=>AppSettings.OllamaModelName,_=>AppSettings.EmbeddingModelName};
    public static string Canonical(string id) => id.EndsWith(":latest") ? id[..^7] : id;
    partial void OnSelectedChanged(ModelChoice? value) => Describe();
    public void Describe()
    {
        OnPropertyChanged(nameof(Title));
        if (Selected is not { } choice) return;
        var active = Canonical(choice.Id)==Canonical(Active);
        Ready = choice.Installed;
        CanApply = !Ready || !active;
        Action = Ready ? UiLanguage.Get("Activate") : UiLanguage.Get("Install");
        var size = UiLanguage.Translate(choice.Size);
        if (!AppSettings.UseEnglish && (size.EndsWith(" GB") || size.EndsWith(" MB")))
        {
            var number = size[..^3].Replace("~", "حدود ").Replace('.', '٫');
            size = string.Concat(number.Select(c => char.IsAsciiDigit(c) ? (char)('۰' + c - '0') : c))
                + (size.EndsWith(" GB") ? " گیگابایت" : " مگابایت");
        }
        Caption = (choice.Recommended ? UiLanguage.Get("Recommended") : "") + size + (active && Ready ? UiLanguage.Get("ActiveSuffix") : "");
    }
}

public partial class SetupViewModel : ViewModelBase
{
    private readonly SystemSetupService _setup = new();
    private CancellationTokenSource? _transfer;
    private (int Kind,string Id)? _pending;
    private Dictionary<string,long> _installed = new();
    private bool _online;
    private long _bytes;
    private int _revision;
    public ModelRow[] Rows { get; }
    [ObservableProperty] private string _cpu = "…";
    [ObservableProperty] private string _memory = "…";
    [ObservableProperty] private string _service = UiLanguage.Get("Checking");
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _downloading;
    [ObservableProperty] private bool _retry;
    [ObservableProperty] private bool _needsBrew;
    [ObservableProperty] private bool _needsAudio;
    [ObservableProperty] private bool _needsService;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _job = "";
    [ObservableProperty] private string _custom = "";
    [ObservableProperty] private int _kind;
    [ObservableProperty] private int _percent;
    [ObservableProperty] private bool _unknown;
    [ObservableProperty] private string _sidebar = UiLanguage.Get("CheckingModel");

    public SetupViewModel()
    {
        Rows = [
            new(this,0,"تبدیل گفتار به متن","Whisper.cpp","M2 10V16 M7 5V21 M12 1V25 M17 6V20 M22 10V16","#20699FFF","#126BEE"),
            new(this,1,"مدل زبانی","Ollama","M12 5 C9 -1 4 3 5 7 C0 8 0 13 3 15 C0 20 7 24 9 22 Q12 24 12 20 V5 C16 -1 21 3 19 7 C25 9 24 14 21 15 C24 20 18 24 15 22 L12 20 M5 7 Q9 8 8 11 M19 7 Q15 8 16 11 M4 16 L8 15 M20 16 L16 15","#259454FF","#984CF3"),
            new(this,2,"جستجوی معنایی","Embedding","M8 5 A4 4 0 1 0 16 5 A4 4 0 1 0 8 5 M1 20 A4 4 0 1 0 9 20 A4 4 0 1 0 1 20 M15 20 A4 4 0 1 0 23 20 A4 4 0 1 0 15 20 M4 16L10 8 M14 8L20 16 M9 20H15","#250CC4B4","#00A798")
        ];
        RefreshStatuses();
    }

    public void Localize()
    {
        Sidebar=UiLanguage.Translate(Sidebar);
        Message=UiLanguage.Translate(Message);
        Service=UiLanguage.Translate(Service);
        foreach (var row in Rows) row.Describe();
    }

    public void RefreshStatuses() => _ = RefreshAsync();
    [RelayCommand] private async Task RefreshAsync()
    {
        var revision = ++_revision;
        var hardware = await Task.Run(ModelManager.Hardware);
        Dictionary<string,long>? models = null;
        try { models = await ModelManager.InstalledAsync(); } catch (Exception) { }
        if (revision!=_revision) return;
        (Cpu,_bytes)=hardware;
        Memory = _bytes>0 ? $"{_bytes/1073741824d:0.#} GB" : UiLanguage.Get("Unknown");
        _online = models!=null;
        _installed = models ?? new();
        Service = _online ? UiLanguage.Get("Running") : UiLanguage.Get("Offline");
        NeedsBrew = OperatingSystem.IsMacOS() && !_setup.IsHomebrewInstalled();
        NeedsAudio = !_setup.IsCommandInstalled("ffmpeg");
        NeedsService = !_online;
        foreach(var row in Rows)
        {
            var active = row.Active;
            var choices = new List<ModelChoice>();
            if (row.Kind==0)
            {
                var recommended = _bytes is >0 and <8589934592 ? "small" : "large-v3-turbo";
                foreach(var option in WhisperModels.All)
                {
                    var path = Path.Combine(AppSettings.ModelsDirectory,option.FileName);
                    var file = new FileInfo(path);
                    choices.Add(new(option.DisplayName.Split('—','⭐')[0].Trim(),path,
                        file.Exists ? Size(file.Length) : option.SizeLabel,
                        _setup.IsCommandInstalled("whisper-cli") && file.Exists && file.Length>0,option.Id==recommended));
                }
                if (choices.All(x=>x.Id!=active) && File.Exists(active))
                    choices.Add(new(Path.GetFileName(active),active,Size(new FileInfo(active).Length),_setup.IsCommandInstalled("whisper-cli")));
            }
            else
            {
                choices.AddRange(_installed.Select(m=>new ModelChoice(m.Key,m.Key,Size(m.Value),true)));
                if (choices.All(x=>ModelRow.Canonical(x.Id)!=ModelRow.Canonical(active)))
                    choices.Insert(0,new(active,active,_online?UiLanguage.Get("NotInstalled"):UiLanguage.Get("ServiceOff"),false));
            }
            row.Options=choices.ToArray();
            row.Selected=choices.FirstOrDefault(x=>ModelRow.Canonical(x.Id)==ModelRow.Canonical(active)) ?? choices.First();
            row.Describe();
        }
        Sidebar = Rows[1].Ready ? UiLanguage.Get("Ready") : UiLanguage.Get("Unavailable");
    }

    private static string Size(long n) => n>=1073741824 ? $"{n/1073741824d:0.##} GB" : $"{n/1048576d:0.#} MB";
    private static void Activate(int kind,string id)
    {
        if(kind==0) AppSettings.WhisperModelPath=id;
        else if(kind==1) AppSettings.OllamaModelName=id;
        else AppSettings.EmbeddingModelName=id;
    }

    [RelayCommand] private async Task ApplyAsync(ModelRow row)
    {
        if(Busy || row.Selected is not { } choice) return;
        if(!choice.Installed) { await DownloadAsync(row.Kind,choice.Id); return; }
        Busy=true;
        Message=UiLanguage.Get("Compatibility");
        try { await ModelManager.TestAsync(row.Kind,choice.Id); }
        catch(Exception ex) { Message=UiLanguage.Get("NotActive")+ex.Message; return; }
        finally { Busy=false; }
        Activate(row.Kind,choice.Id);
        row.Describe();
        Message = UiLanguage.Get("Activated");
        if(row.Kind==1) Sidebar=UiLanguage.Get("Ready");
    }

    [RelayCommand] private async Task TestAsync(ModelRow row)
    {
        if(Busy || row.Selected is not {Installed:true} choice) return;
        Busy=true;
        Message=UiLanguage.Get("Testing") + choice.Name + "…";
        try
        {
            await ModelManager.TestAsync(row.Kind,choice.Id);
            Message=UiLanguage.Get("TestPass") + choice.Name;
        }
        catch(Exception ex) { Message=UiLanguage.Get("TestFail")+ex.Message; }
        finally { Busy=false; }
    }

    [RelayCommand] private void Pause() => _transfer?.Cancel();
    [RelayCommand] private Task ResumeAsync() => _pending is { } p ? DownloadAsync(p.Kind,p.Id) : Task.CompletedTask;
    [RelayCommand] private async Task AddAsync()
    {
        var name=Custom.Trim();
        if(string.IsNullOrWhiteSpace(name) || name.Any(char.IsWhiteSpace)) { Message=UiLanguage.Get("EnterModel"); return; }
        await DownloadAsync(Kind+1,name);
    }

    private void Progress(int value,string status)
    {
        Unknown=value<0;
        Percent=Math.Clamp(value,0,100);
        Message=status;
    }

    private async Task DownloadAsync(int kind,string id)
    {
        if(Busy) return;
        Busy=true;
        Retry=false;
        _pending=(kind,id);
        using var transfer = new CancellationTokenSource();
        _transfer=transfer;
        Job=kind==0 ? Path.GetFileName(id) : id;
        Progress(-1,UiLanguage.Get("Preparing"));
        var log = new Progress<string>(s=> { if (_transfer==transfer && !Downloading) Message=s; });
        try
        {
            if(kind==0)
            {
                if(!_setup.IsCommandInstalled("whisper-cli")) await _setup.RunBrewInstallAsync("whisper-cpp",log);
                if(!File.Exists(id) || new FileInfo(id).Length==0)
                {
                    var model=WhisperModels.All.First(m=>m.FileName==Path.GetFileName(id));
                    Downloading=true;
                    await _setup.DownloadFileAsync(model.Url,id,new Progress<int>(n=>{
                        if (_transfer==transfer && Downloading) Progress(n,UiLanguage.Get("Downloading"));
                    }),transfer.Token);
                }
            }
            else
            {
                if(!_online) await StartServiceAsync(log);
                Downloading=true;
                await ModelManager.PullAsync(id,Progress,transfer.Token);
            }
            transfer.Token.ThrowIfCancellationRequested();
            Downloading=false;
            Progress(100,UiLanguage.Get("TestingDownload"));
            await ModelManager.TestAsync(kind,id);
            Activate(kind,id);
            Message=UiLanguage.Get("Completed");
            _pending=null;
        }
        catch(OperationCanceledException) when(transfer.IsCancellationRequested) { Retry=true; Message=UiLanguage.Get("Stopped"); }
        catch(Exception ex) { Retry=true; Message=ex.Message; }
        finally
        {
            _transfer=null;
            Downloading=false;
            await RefreshAsync();
            Busy=false;
        }
    }

    private async Task StartServiceAsync(IProgress<string> log)
    {
        if(!_setup.IsCommandInstalled("ollama")) await _setup.RunBrewInstallAsync("ollama",log);
        await _setup.RunBrewServiceStartAsync("ollama",log);
        for(int i=0;i<10;i++)
        {
            try { await ModelManager.InstalledAsync(); return; }
            catch(HttpRequestException) { await Task.Delay(500); }
        }
        throw new IOException(UiLanguage.Get("NoOllama"));
    }

    [RelayCommand] private async Task InstallAsync(string package)
    {
        if(Busy) return;
        Busy=true;
        var log=new Progress<string>(s=>Message=s);
        try
        {
            if(package=="brew")
            {
                _setup.OpenTerminalWithHomebrewInstall();
                Message=UiLanguage.Get("Brew");
            }
            else if(package=="ollama") await StartServiceAsync(log);
            else await _setup.RunBrewInstallAsync("ffmpeg",log);
        }
        catch(Exception ex) { Message=ex.Message; }
        finally { await RefreshAsync(); Busy=false; }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using VoiceDiary.Models;
using VoiceDiary.Services;

namespace VoiceDiary.ViewModels;
 
public partial class ArchiveViewModel : ViewModelBase
{
    private readonly ArchiveService _archiveService = new();
 
    public ObservableCollection<DiaryEntry> Entries { get; } = new();
 
    public void Refresh()
    {
        Entries.Clear();
        foreach (var entry in _archiveService.LoadEntries())
            Entries.Add(entry);
    }
 
    [RelayCommand]
    private void OpenFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
 
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
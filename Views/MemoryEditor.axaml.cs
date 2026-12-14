using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VoiceDiary.Services;

namespace VoiceDiary.Views;

public partial class MemoryEditor : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly MemoryCard _card = null!;
    private readonly MemoryDetails _original = null!;
    private readonly bool _trash;
    private bool _confirmed, _saving;

    public MemoryEditor() => InitializeComponent();

    public MemoryEditor(MemoryCard card, MemoryDetails data, bool trash) : this()
    {
        _card = card;
        _original = data;
        _trash = trash;
        When.Text = card.Date + "  " + card.Weather;
        Fill(data);
        Note.Text = data.Markdown;
        Raw.Text = data.Raw;
        if (trash)
        {
            DeleteButton.Content = "بازیابی خاطره";
            SaveButton.IsVisible = Suggest.IsVisible = false;
            Heading.IsReadOnly = Tags.IsReadOnly = Note.IsReadOnly = Summary.IsReadOnly = true;
        }
        Closing += (_, e) => e.Cancel = _saving;
        Closed += (_, _) => _cancel.Cancel();
    }

    private void Fill(MemoryDetails data)
    {
        Heading.Text = data.Title;
        Summary.Text = data.Summary;
        Tags.Text = data.Tags;
    }

    private MemoryDetails Read() => new(Heading.Text?.Trim() ?? "", Summary.Text ?? "",Tags.Text ?? "",Note.Text ?? "",_original.Raw);

    private async void Generate(object? sender, RoutedEventArgs e)
    {
        Suggest.IsEnabled = SaveButton.IsEnabled = DeleteButton.IsEnabled = false;
        Message.Text = "در حال تحلیل با Ollama…";
        try
        {
            var input = Read();
            var output = await TimelineStore.SuggestAsync(input,_cancel.Token);
            if (Read() != input) { Message.Text = "متن تغییر کرد. دوباره پیشنهاد بگیرید."; return; }
            Fill(output);
            Message.Text = "پیشنهاد را بررسی کنید و برای ثبت آن ذخیره را بزنید.";
        }
        catch (Exception ex) { Message.Text = "پیشنهاد آماده نشد. " + ex.Message; }
        finally { Suggest.IsEnabled = SaveButton.IsEnabled = DeleteButton.IsEnabled = true; }
    }

    private void Dismiss(object? sender, RoutedEventArgs e) => Close(false);
    private async void Save(object? sender, RoutedEventArgs e)
    {
        var data = Read();
        if (data.Title.Length == 0) { Message.Text = "عنوان را وارد کنید."; return; }
        _saving = true;
        IsEnabled = false;
        try { await TimelineStore.Shared.EditAsync(_card.Key,_original,data); }
        catch (Exception ex) { Message.Text = ex.Message; return; }
        finally { _saving = false; IsEnabled = true; }
        Close(true);
    }

    private async void Delete(object? sender, RoutedEventArgs e)
    {
        if (!_trash && !_confirmed)
        {
            _confirmed = true;
            Message.Text = "خاطره از آرشیو و جستجو کنار می‌رود. فایل‌ها برای بازیابی باقی می‌مانند.";
            DeleteButton.Content = "تأیید انتقال";
            return;
        }
        try { await TimelineStore.Shared.TrashAsync(_card.Key,!_trash); Close(true); }
        catch (Exception ex) { Message.Text = ex.Message; }
    }
}

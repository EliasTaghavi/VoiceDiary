using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

/// <summary>پاسخ کوتاه به سؤال کاربر بر اساس یادداشت‌های پیداشده (RAG ساده).</summary>
public class DiaryAnswerService
{
    private const int MaxNotes = 5;
    private const int MaxCharsPerNote = 2000;

    private const string SystemPrompt =
        "تو دستیار دفترچه خاطرات شخصی کاربر هستی. فقط بر اساس یادداشت‌های داده‌شده به سؤال پاسخ بده. " +
        "اگر پاسخ در یادداشت‌ها نیست، صریحاً بگو که پیدا نکردی و حدس نزن. " +
        "هر جا لازم است تاریخ یادداشت مربوط را دقیقاً به همان صورتی که در برچسب یادداشت آمده ذکر کن. " +
        "اعداد و اسامی را عیناً از متن بیاور. پاسخ کوتاه، دقیق و به فارسی باشد.";

    private readonly OllamaService _ollama;

    public string? LastError { get; private set; }

    public DiaryAnswerService(OllamaService ollama) => _ollama = ollama;

    public async Task<string?> AnswerAsync(
        string question, IReadOnlyList<SearchHit> hits, CancellationToken ct = default)
    {
        var prompt = new StringBuilder("یادداشت‌ها:\n");

        var number = 1;
        foreach (var hit in hits.Take(MaxNotes))
        {
            var content = hit.Content.Length > MaxCharsPerNote ? hit.Content[..MaxCharsPerNote] : hit.Content;
            prompt.AppendLine($"--- یادداشت {number++} | تاریخ: {PersianDate.Format(hit.Timestamp)} ---");
            prompt.AppendLine(content);
        }

        prompt.AppendLine();
        prompt.AppendLine($"سؤال: {question}");

        var answer = await _ollama.GenerateAsync(SystemPrompt, prompt.ToString(), ct);
        LastError = _ollama.LastError;
        return answer;
    }
}

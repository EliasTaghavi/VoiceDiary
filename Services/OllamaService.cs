using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public class OllamaService
{
    private static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri("http://localhost:11434"),
        Timeout = TimeSpan.FromMinutes(5),
    };

    private const string FormatSystemPrompt =
        "متن زیر یک یادداشت خام از دفترچه خاطرات صوتی است. آن را در قالب Markdown بازنویسی کن: " +
        "تاریخ‌ها را واضح مشخص کن، اسم افراد را **پررنگ** کن، ساختار پاراگراف را حفظ کن. " +
        "فقط متن نهایی Markdown را برگردان، بدون هیچ توضیح اضافه.";

    public string? LastError { get; private set; }

    public Task<string?> FormatAsMarkdownAsync(string rawText) =>
        GenerateAsync(FormatSystemPrompt, rawText);

    /// <summary>تولید متن با مدل زبانی انتخاب‌شده (AppSettings.OllamaModelName).</summary>
    public async Task<string?> GenerateAsync(string system, string prompt, CancellationToken ct = default)
    {
        LastError = null;

        var request = new
        {
            model = AppSettings.OllamaModelName,
            system,
            prompt,
            stream = false,
        };

        try
        {
            using var response = await Http.PostAsJsonAsync("/api/generate", request, ct);

            if (!response.IsSuccessStatusCode)
            {
                LastError = $"{UiLanguage.Get("ErrorOllama")} ({(int)response.StatusCode}): {await response.Content.ReadAsStringAsync(ct)}";
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return doc.RootElement.GetProperty("response").GetString()?.Trim();
        }
        catch (HttpRequestException ex)
        {
            LastError = ConnectionHint(ex);
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            LastError = UiLanguage.Get("Timeout");
            return null;
        }
    }

    /// <summary>تبدیل متن به بردار معنایی با مدل embedding (AppSettings.EmbeddingModelName).</summary>
    public async Task<float[]?> EmbedAsync(string text, CancellationToken ct = default)
    {
        LastError = null;
        var model = AppSettings.EmbeddingModelName;

        try
        {
            using var response = await Http.PostAsJsonAsync("/api/embed", new { model, input = text }, ct);

            if (!response.IsSuccessStatusCode)
            {
                LastError = response.StatusCode == HttpStatusCode.NotFound
                    ? $"مدل embedding «{model}» نصب نیست. از تب «راه‌اندازی» (مرحله ۵) نصبش کن."
                    : $"{UiLanguage.Get("ErrorOllama")} ({(int)response.StatusCode}): {await response.Content.ReadAsStringAsync(ct)}";
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var first = doc.RootElement.GetProperty("embeddings")[0];

            var vector = new float[first.GetArrayLength()];
            var i = 0;
            foreach (var value in first.EnumerateArray())
                vector[i++] = value.GetSingle();

            return vector;
        }
        catch (HttpRequestException ex)
        {
            LastError = ConnectionHint(ex);
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            LastError = UiLanguage.Get("Timeout");
            return null;
        }
    }

    public async Task<bool> IsModelInstalledAsync(string model, CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync("/api/tags", ct);
            if (!response.IsSuccessStatusCode) return false;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            foreach (var m in doc.RootElement.GetProperty("models").EnumerateArray())
            {
                var name = m.GetProperty("name").GetString();
                if (name == model || name == model + ":latest") return true;
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ConnectionHint(HttpRequestException ex) =>
        "اتصال به Ollama ناموفق بود. مطمئن شو Ollama در حال اجراست (تب «راه‌اندازی»، مرحله ۴).\n" + ex.Message;
}

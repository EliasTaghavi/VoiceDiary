using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDiary.Services;

public static class TextNormalizer
{
    private static readonly Regex MarkdownNoise = new(@"[*#>`]+", RegexOptions.Compiled);
    private static readonly Regex ListMarker = new(@"^\s*[-+]\s+", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex ExtraBlankLines = new(@"\n{3,}", RegexOptions.Compiled);
    private static readonly Regex Harakat = new(@"[\u064B-\u065F\u0670]", RegexOptions.Compiled);
    private static readonly Regex NonWord = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);

    private static readonly HashSet<string> Stopwords = new()
    {
        "و", "در", "به", "از", "که", "این", "آن", "با", "برای", "را", "من", "تو", "ما", "شما", "او",
        "کی", "چه", "چی", "چرا", "کجا", "کدام", "بود", "است", "شد", "هم", "یا", "تا", "اما", "اگر",
        "بر", "هر", "آیا", "می",
    };

    /// <summary>متن Markdown را به متن ساده تبدیل می‌کند (برای embedding و پرامپت).</summary>
    public static string ToPlainText(string markdown)
    {
        var text = markdown.Replace("\r\n", "\n");
        text = MarkdownNoise.Replace(text, "");
        text = ListMarker.Replace(text, "");
        text = ExtraBlankLines.Replace(text, "\n\n");
        return NormalizeLetters(text).Trim();
    }

    /// <summary>نرمال‌سازی برای ایندکس کلیدواژه‌ای (FTS5): یکسان‌سازی حروف، ارقام و نیم‌فاصله.</summary>
    public static string NormalizeForSearch(string text)
    {
        var normalized = Harakat.Replace(NormalizeLetters(text), "");
        var sb = new StringBuilder(normalized.Length);

        foreach (var ch in normalized)
        {
            sb.Append(ch switch
            {
                '\u200C' => ' ',
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')),
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')),
                _ => char.ToLowerInvariant(ch),
            });
        }

        return sb.ToString();
    }

    public static List<string> Tokenize(string query) =>
        NonWord.Split(NormalizeForSearch(query))
            .Where(t => t.Length >= 2 && !Stopwords.Contains(t))
            .Distinct()
            .ToList();

    // ي ى ك ـ (عربی/کشیده) -> ی ی ک (حذف)
    private static string NormalizeLetters(string text) =>
        text.Replace('\u064A', '\u06CC')
            .Replace('\u0649', '\u06CC')
            .Replace('\u0643', '\u06A9')
            .Replace("\u0640", "");
}

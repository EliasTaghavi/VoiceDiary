using VoiceDiary.Models;

namespace VoiceDiary.Services;

public static class WhisperModels
{
    public static readonly WhisperModelOption[] All =
    {
        new("tiny", "Tiny — سریع، دقت پایین", "~۷۵ مگابایت", "ggml-tiny.bin", false),
        new("base", "Base — دقت ضعیف روی فارسی", "~۱۴۲ مگابایت", "ggml-base.bin", false),
        new("small", "Small", "~۴۶۶ مگابایت", "ggml-small.bin", false),
        new("medium", "Medium", "~۱.۵ گیگابایت", "ggml-medium.bin", false),
        new("large-v3-turbo", "Large v3 Turbo ⭐ پیشنهاد ما", "~۱.۵ گیگابایت", "ggml-large-v3-turbo.bin", true),
        new("large-v3", "Large v3 — دقیق‌ترین، کندتر", "~۲.۹ گیگابایت", "ggml-large-v3.bin", false),
    };
}
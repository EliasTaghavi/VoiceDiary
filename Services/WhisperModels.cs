using VoiceDiary.Models;

namespace VoiceDiary.Services;

public static class WhisperModels
{
    public static readonly WhisperModelOption[] All =
    {
        new("tiny", "Tiny — سریع، دقت پایین", "~75 MB", "ggml-tiny.bin", false),
        new("base", "Base — دقت ضعیف روی فارسی", "~142 MB", "ggml-base.bin", false),
        new("small", "Small", "~466 MB", "ggml-small.bin", false),
        new("medium", "Medium", "~1.5 GB", "ggml-medium.bin", false),
        new("large-v3-turbo", "Large v3 Turbo", "~1.5 GB", "ggml-large-v3-turbo.bin", true),
        new("large-v3", "Large v3", "~2.9 GB", "ggml-large-v3.bin", false),
    };
}
namespace VoiceDiary.Models;

public record WhisperModelOption(
    string Id,
    string DisplayName,
    string SizeLabel,
    string FileName,
    bool Recommended)
{
    public string Url => $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{FileName}";
}
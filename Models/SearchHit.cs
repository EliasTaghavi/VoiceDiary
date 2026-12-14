using System;

namespace VoiceDiary.Models;

public record SearchHit(string Key, DateTime Timestamp, string Content, double Score);

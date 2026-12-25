using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpeakFlow.Services;

public sealed class AppSettings
{
    internal static IReadOnlyList<double> PlaybackSpeeds { get; } = Array.AsReadOnly(new[] { 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 });
    public double PlaybackSpeed { get; set; } = 1.0;
    public string? VoiceName { get; set; }
    public string? VoiceKey { get; set; }
    public string? VoiceEngine { get; set; }
    public string HelloModelEndpoint { get; set; } = HelloModelSpeechClient.DefaultEndpoint;
    public string? HelloModelModelId { get; set; }
    public string Language { get; set; } = "zh-CN";
    public Dictionary<string, string> Hotkeys { get; set; } = new()
    {
        ["ReadSelected"] = "Ctrl+Alt+R",
        ["ReadClipboard"] = "Ctrl+Alt+C",
        ["Stop"] = "Ctrl+Alt+S",
        ["Quit"] = "Ctrl+Alt+Q"
    };
    public PathSettings Paths { get; set; } = new();

    // Preserve fields from legacy/newer versions, including UpdatedAt.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class PathSettings
{
    public string ConfigPath { get; set; } = @".\config.json";
    public string AudioExportRoot { get; set; } = @".\audio";
    public string CacheRoot { get; set; } = @".\cache";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

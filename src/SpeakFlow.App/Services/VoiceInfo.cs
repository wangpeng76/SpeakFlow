namespace SpeakFlow.Services;

public sealed record VoiceInfo(string Key, string Name, string Engine, string Culture, string Gender, string Id)
{
    public string? ModelId { get; init; }
    public bool IsDefault { get; init; }
    public string DisplayName => Engine switch
    {
        "Edge" => $"{EdgeFriendlyName} ({Culture}, Edge在线)",
        "OneCore" => $"{Name} ({Culture}, OneCore)",
        _ => $"{Name} ({Engine})"
    };

    private string EdgeFriendlyName
    {
        get
        {
            var name = Id[(Id.LastIndexOf('-') + 1)..];
            return name.EndsWith("Neural", System.StringComparison.Ordinal)
                ? $"Microsoft {name[..^6]} Neural"
                : Name;
        }
    }
}

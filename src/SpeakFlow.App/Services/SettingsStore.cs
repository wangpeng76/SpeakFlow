using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SpeakFlow.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };
    private readonly string appRoot;
    private readonly string pointerPath;
    private readonly string legacyPath;
    private readonly object gate = new();

    public string ConfigPath { get; private set; }
    public string AudioExportRoot { get; private set; }
    public string CacheRoot { get; }
    public string? Warning { get; private set; }

    public SettingsStore(string appRoot)
        : this(appRoot, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CodexReadAloud", "config.json")) { }

    // The test seam prevents isolated checks from reading the user's real AppData configuration.
    internal SettingsStore(string appRoot, string legacyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appRoot);
        this.appRoot = Path.GetFullPath(appRoot);
        this.legacyPath = legacyPath;
        pointerPath = Path.Combine(this.appRoot, "config-location.json");
        ConfigPath = Path.Combine(this.appRoot, "config.json");
        AudioExportRoot = Path.Combine(this.appRoot, "audio");
        CacheRoot = Path.Combine(this.appRoot, "cache");
    }

    // Loading never creates directories, migrates files, or writes defaults over a bad source.
    public AppSettings Load()
    {
        lock (gate)
        {
            Warning = null;
            ConfigPath = Path.Combine(appRoot, "config.json");
            AudioExportRoot = Path.Combine(appRoot, "audio");
            if (File.Exists(pointerPath) || Directory.Exists(pointerPath))
            {
                try
                {
                    var pointer = ReadPointer(pointerPath);
                    ConfigPath = ResolveLoadedPath(pointer.ConfigPath, ConfigPath, "配置文件位置");
                    ValidateConfigPath(ConfigPath);
                }
                catch (Exception ex) when (IsConfigError(ex))
                {
                    ConfigPath = Path.Combine(appRoot, "config.json");
                    Warn("配置位置指针无法读取，已使用程序目录。请修复或另行备份该指针后再保存；原文件未修改。");
                }
            }

            var source = ConfigPath;
            if (!File.Exists(source) && !Directory.Exists(source) && File.Exists(legacyPath))
            {
                source = legacyPath;
                Warn("已读取旧 AppData 配置；下次手动保存将写入当前配置位置，旧文件会保留。");
            }

            var settings = new AppSettings();
            if (File.Exists(source) || Directory.Exists(source))
            {
                try { settings = ReadSettings(source); }
                catch (Exception ex) when (IsConfigError(ex))
                {
                    Warn("配置无法读取，暂用默认设置。原文件未修改；损坏的目标配置不能被直接覆盖。");
                }
            }
            NormalizeDefaults(settings);
            // The pointer is authoritative. Embedded paths may refer to the computer copied from.
            AudioExportRoot = ResolveLoadedPath(settings.Paths.AudioExportRoot,
                Path.Combine(appRoot, "audio"), "音频保存路径");
            if (File.Exists(AudioExportRoot))
            {
                AudioExportRoot = Path.Combine(appRoot, "audio");
                Warn("音频保存路径不是目录，暂用程序目录下的 audio。");
            }
            SetPaths(settings, ConfigPath, AudioExportRoot);
            return settings;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate) { Persist(settings, ConfigPath, AudioExportRoot); }
    }

    // Validates both paths and both existing JSON files before writing or publishing new state.
    // A pointer-write failure leaves the original active location and settings.Paths unchanged.
    public void UpdatePaths(AppSettings settings, string configPath, string audioExportRoot)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            var config = ResolvePath(configPath);
            var audio = ResolvePath(audioExportRoot);
            Persist(settings, config, audio);
        }
    }

    private void Persist(AppSettings settings, string config, string audio)
    {
        ValidateConfigPath(config);
        ValidateDirectory(audio);
        ValidateDirectory(CacheRoot);
        if (SamePath(config, audio) || IsWithin(audio, config) || IsWithin(CacheRoot, config))
            throw new ArgumentException("配置文件与音频或缓存目录不能重叠。");

        // Check existing files even when Load was not called, or another process changed them.
        var previousConfig = ReadExisting(config, false);
        var previousPointer = ReadExisting(pointerPath, true);
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;
        NormalizeDefaults(copy);
        SetPaths(copy, config, audio);
        copy.AdditionalData ??= new();
        copy.AdditionalData["UpdatedAt"] = JsonSerializer.SerializeToElement(DateTime.Now.ToString("s"));
        var configJson = JsonSerializer.Serialize(copy, JsonOptions);
        var pointer = previousPointer is null ? new ConfigPointer() : ReadPointer(pointerPath);
        pointer.ConfigPath = Portable(config);
        pointer.UpdatedAt = DateTime.Now.ToString("s");
        var pointerJson = JsonSerializer.Serialize(pointer, JsonOptions);

        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        Directory.CreateDirectory(audio);
        Directory.CreateDirectory(CacheRoot);
        AtomicSave(config, configJson, previousConfig);
        try
        {
            // Keep the old object format, including for the default location (no pointer deletion).
            AtomicSave(pointerPath, pointerJson, previousPointer);
        }
        catch (Exception ex) when (IsConfigError(ex))
        {
            Warn("配置内容已保存，但位置指针未保存；当前路径设置未切换，原配置及指针备份均保留。");
            throw new IOException("配置位置指针保存失败；路径设置尚未切换。", ex);
        }
        ConfigPath = config;
        AudioExportRoot = audio;
        SetPaths(settings, config, audio);
    }

    private static byte[]? ReadExisting(string path, bool pointer)
    {
        if (Directory.Exists(path)) throw new IOException("配置目标是目录。");
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var json = Decode(bytes);
            if (pointer) ParsePointer(json);
            else ParseSettings(json);
            return bytes;
        }
        catch (Exception ex) when (IsConfigError(ex))
        {
            throw new IOException("现有配置或位置指针无法读取。为保留原文件，保存已停止；请先修复文件或选择新配置位置。", ex);
        }
    }

    private static string Decode(byte[] bytes) => new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
    private static AppSettings ReadSettings(string path) => ParseSettings(Decode(File.ReadAllBytes(path)));
    private static AppSettings ParseSettings(string json) =>
        JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? throw new JsonException("配置必须是对象。");
    private static ConfigPointer ReadPointer(string path) => ParsePointer(Decode(File.ReadAllBytes(path)));
    private static ConfigPointer ParsePointer(string json)
    {
        var result = JsonSerializer.Deserialize<ConfigPointer>(json, JsonOptions);
        if (result is null || string.IsNullOrWhiteSpace(result.ConfigPath))
            throw new JsonException("位置指针缺少 ConfigPath。");
        return result;
    }

    private static void AtomicSave(string path, string json, byte[]? expected)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        // Stage next to the destination so rename/replace stays on the same volume.
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                   4096, FileOptions.WriteThrough))
        {
            var bytes = new UTF8Encoding(false).GetBytes(json);
            stream.Write(bytes);
            stream.Flush(true);
        }
        if (expected is null)
        {
            File.Move(temp, path); // Never clobber a file that appeared since validation.
        }
        else
        {
            if (!File.ReadAllBytes(path).SequenceEqual(expected))
                throw new IOException("配置已由其他进程修改，请重新加载后再保存。");
            // Preserve a recoverable copy; a failure leaves the uniquely named staged file intact.
            File.Replace(temp, path, path + "." + Guid.NewGuid().ToString("N") + ".bak");
        }
    }

    private string ResolveLoadedPath(string? text, string fallback, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try
        {
            var path = ResolvePath(text);
            if (IsWithin(path, appRoot) || File.Exists(path) || Directory.Exists(path) ||
                Directory.Exists(Path.GetDirectoryName(path))) return path;
        }
        catch (Exception ex) when (IsConfigError(ex)) { }
        Warn(label + "不可用，暂用程序目录下的默认位置。");
        return fallback;
    }

    private string ResolvePath(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var expanded = Environment.ExpandEnvironmentVariables(text.Trim());
        if (Path.IsPathRooted(expanded) && !Path.IsPathFullyQualified(expanded))
            throw new ArgumentException("请使用完整绝对路径或相对程序目录的路径。");
        if (expanded.StartsWith(@"\\?\") || expanded.StartsWith(@"\\.\"))
            throw new ArgumentException("不支持设备路径。");
        // Reject ADS, wildcards, trailing dots/spaces, and Win32 device names.
        // Inspect the input before GetFullPath normalizes away trailing dots in directory names.
        var tail = expanded[Path.GetPathRoot(expanded)!.Length..];
        foreach (var part in tail.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..") continue;
            var stem = part.Split('.')[0].ToUpperInvariant();
            if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                stem is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9'))
                throw new ArgumentException("路径含 Windows 不支持的名称。");
        }
        var result = Path.GetFullPath(expanded, appRoot);
        return Path.TrimEndingDirectorySeparator(result);
    }

    private void ValidateConfigPath(string path)
    {
        if (SamePath(path, pointerPath) || Directory.Exists(path) ||
            !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("配置路径必须是 .json 文件，且不能使用 config-location.json 指针文件。");
        ValidateDirectory(Path.GetDirectoryName(path)!);
    }

    private static void ValidateDirectory(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
            if (File.Exists(current)) throw new IOException("目录路径或其父目录已被文件占用。");
    }

    private static bool SamePath(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a),
        Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    private static bool IsWithin(string path, string root) => SamePath(path, root) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private string Portable(string path) => IsWithin(path, appRoot) ? @".\" + Path.GetRelativePath(appRoot, path) : path;
    private void SetPaths(AppSettings settings, string config, string audio)
    {
        settings.Paths ??= new();
        settings.Paths.ConfigPath = Portable(config);
        settings.Paths.AudioExportRoot = Portable(audio);
        settings.Paths.CacheRoot = Portable(CacheRoot);
    }

    private static void NormalizeDefaults(AppSettings settings)
    {
        if (!AppSettings.PlaybackSpeeds.Contains(settings.PlaybackSpeed)) settings.PlaybackSpeed = 1.0;
        if (string.IsNullOrWhiteSpace(settings.Language)) settings.Language = "zh-CN"; if (string.IsNullOrWhiteSpace(settings.HelloModelEndpoint)) settings.HelloModelEndpoint = HelloModelSpeechClient.DefaultEndpoint;
        settings.Paths ??= new();
        var hotkeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in settings.Hotkeys ?? new()) hotkeys[pair.Key] = pair.Value;
        settings.Hotkeys = hotkeys;
        foreach (var pair in new AppSettings().Hotkeys)
            if (!settings.Hotkeys.TryGetValue(pair.Key, out var value) || string.IsNullOrWhiteSpace(value))
                settings.Hotkeys[pair.Key] = pair.Value;
    }

    private static bool IsConfigError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        ArgumentException or JsonException or NotSupportedException or System.Security.SecurityException;
    private void Warn(string text) => Warning = Warning is null ? text : Warning + Environment.NewLine + text;

    private sealed class ConfigPointer
    {
        public string ConfigPath { get; set; } = "";
        public string? UpdatedAt { get; set; }
        [System.Text.Json.Serialization.JsonExtensionData]
        public Dictionary<string, JsonElement>? AdditionalData { get; set; }
    }

    // Pure format checks: no user files, clipboard, hotkey registration, or startup changes.
    public static void SelfTest()
    {
        var settings = ParseSettings("{\"VoiceName\":\"test\",\"Hotkeys\":null,\"Paths\":null,\"Extra\":42}");
        NormalizeDefaults(settings);
        if (settings.PlaybackSpeed != 1.0 || settings.Language != "zh-CN" || settings.Hotkeys.Count != 4 || settings.Paths is null ||
            !JsonSerializer.Serialize(settings, JsonOptions).Contains("\"Extra\""))
            throw new InvalidOperationException("Legacy configuration self-test failed.");
        foreach (double rate in AppSettings.PlaybackSpeeds.Concat(new[] { -1.0, 0.0, 1.1, 3.0, double.MaxValue }))
        {
            var parsed = ParseSettings(JsonSerializer.Serialize(new { PlaybackSpeed = rate, Extra = 42 }));
            NormalizeDefaults(parsed);
            double expected = AppSettings.PlaybackSpeeds.Contains(rate) ? rate : 1.0;
            if (parsed.PlaybackSpeed != expected || parsed.AdditionalData?["Extra"].GetInt32() != 42)
                throw new InvalidOperationException("Playback speed configuration normalization failed.");
        }
        if (ParsePointer("{\"ConfigPath\":\".\\\\settings.json\",\"UpdatedAt\":\"2026-09-06T12:00:00\"}").ConfigPath != @".\settings.json")
            throw new InvalidOperationException("Pointer self-test failed.");
        foreach (var invalid in new[] { "null", "[]", "{", "{\"Hotkeys\":false}" })
        {
            try { ParseSettings(invalid); }
            catch (JsonException) { continue; }
            throw new InvalidOperationException("Malformed configuration was accepted.");
        }
        var root = Path.Combine(Path.GetTempPath(), "SpeakFlow-format-selftest");
        var store = new SettingsStore(root, Path.Combine(root, "legacy.json"));
        if (store.Portable(store.ResolvePath(@".\data\settings.json")) != @".\data\settings.json" ||
            IsWithin(root + "-other", root))
            throw new InvalidOperationException("Portable path self-test failed.");
        foreach (var invalid in new[] { "", @"C:relative.json", @".\CON.json", @".\file.json:stream", @".\folder.\file.json" })
        {
            try { store.ResolvePath(invalid); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("Invalid path was accepted.");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SpeakFlow.Services;

/// <summary>Creates synthetic fixtures under the supplied root; never touches native Windows state.</summary>
public static class WindowsServiceChecks
{
    public static IReadOnlyList<string> Run(string isolatedRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(isolatedRoot);
        // Never overwrite a previous test run or anything supplied by the caller.
        var root = Path.Combine(Path.GetFullPath(isolatedRoot), "windows-services-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var results = new List<string>();

        SettingsStore.SelfTest();
        WindowsIntegration.SelfTest();
        results.Add("Configuration/hotkey format and native INPUT layout checks passed.");

        var roundTripRoot = Path.Combine(root, "round-trip");
        var store = NewStore(roundTripRoot);
        var settings = store.Load();
        Check(!Directory.Exists(roundTripRoot), "Load must not create files or directories.");
        Check(settings.Language == "zh-CN" && settings.Hotkeys.Count == 4, "Missing config must use defaults.");
        settings.VoiceName = "Synthetic voice";
        settings.VoiceKey = "Synthetic key";
        settings.VoiceEngine = "SAPI";
        settings.Language = "en-US";
        settings.PlaybackSpeed = 1.75;
        settings.Hotkeys["ReadSelected"] = "Ctrl+Shift+R";
        store.Save(settings);
        var loaded = NewStore(roundTripRoot).Load();
        Check(loaded.VoiceName == settings.VoiceName && loaded.VoiceKey == settings.VoiceKey &&
              loaded.VoiceEngine == settings.VoiceEngine && loaded.Language == "en-US" && loaded.PlaybackSpeed == 1.75 &&
              loaded.Hotkeys["ReadSelected"] == "Ctrl+Shift+R", "Configuration round trip lost settings.");
        Check(loaded.Paths.ConfigPath == @".\config.json" && loaded.Paths.CacheRoot == @".\cache",
            "Default paths must serialize relative to the app root.");
        using (var pointer = JsonDocument.Parse(File.ReadAllText(Path.Combine(roundTripRoot, "config-location.json"))))
        {
            Check(pointer.RootElement.GetProperty("ConfigPath").GetString() == @".\config.json" &&
                  pointer.RootElement.GetProperty("UpdatedAt").ValueKind == JsonValueKind.String,
                "Pointer must retain the legacy object format.");
        }
        results.Add("Read-only Load and complete configuration/default-pointer round trip passed.");

        var oldConfig = store.ConfigPath;
        var oldBytes = File.ReadAllBytes(oldConfig);
        store.UpdatePaths(settings, @".\preferences\settings.json", @".\exports");
        Check(File.ReadAllBytes(oldConfig).SequenceEqual(oldBytes), "Path migration changed the original config.");
        Check(settings.Paths.ConfigPath == @".\preferences\settings.json" && settings.Paths.AudioExportRoot == @".\exports",
            "Migrated paths must remain portable.");
        var relocatedRoot = Path.Combine(root, "relocated");
        Directory.CreateDirectory(Path.Combine(relocatedRoot, "preferences"));
        File.Copy(store.ConfigPath, Path.Combine(relocatedRoot, "preferences", "settings.json"));
        File.Copy(Path.Combine(roundTripRoot, "config-location.json"), Path.Combine(relocatedRoot, "config-location.json"));
        var relocated = NewStore(relocatedRoot);
        var relocatedSettings = relocated.Load();
        Check(relocated.ConfigPath == Path.Combine(relocatedRoot, "preferences", "settings.json") &&
              relocated.AudioExportRoot == Path.Combine(relocatedRoot, "exports") &&
              relocatedSettings.VoiceName == "Synthetic voice", "Relative paths did not follow the moved app root.");
        results.Add("Path migration retains the old file and resolves relative config/audio paths after relocation.");

        var precedenceRoot = Path.Combine(root, "precedence");
        WriteFixture(precedenceRoot, "config.json", """
            {"VoiceName":"Default fixture","Paths":{"ConfigPath":".\\ignored.json","CacheRoot":".\\old-cache"}}
            """);
        WriteFixture(precedenceRoot, "ignored.json", """{"VoiceName":"Wrong fixture"}""");
        var precedence = NewStore(precedenceRoot);
        Check(precedence.Load().VoiceName == "Default fixture" && precedence.ConfigPath == Path.Combine(precedenceRoot, "config.json"),
            "Embedded ConfigPath must not redirect the default config.");
        Check(precedence.CacheRoot == Path.Combine(precedenceRoot, "cache"), "Legacy custom cache must not relocate the portable cache.");
        WriteFixture(precedenceRoot, "selected.json", """
            {"VoiceName":"Pointer fixture","Paths":{"ConfigPath":".\\ignored.json"}}
            """);
        WriteFixture(precedenceRoot, "config-location.json", """{"ConfigPath":".\\selected.json","UpdatedAt":"2026-09-06T12:00:00"}""");
        var pointed = NewStore(precedenceRoot);
        Check(pointed.Load().VoiceName == "Pointer fixture" && pointed.ConfigPath == Path.Combine(precedenceRoot, "selected.json"),
            "Pointer must take precedence over default and embedded paths.");
        results.Add("Default/pointer precedence and fixed app-local cache checks passed.");

        var legacyRoot = Path.Combine(root, "legacy-source");
        var legacyFile = WriteFixture(legacyRoot, "legacy.json", """
            {"VoiceName":"Legacy fixture","Hotkeys":null,"Paths":{"ConfigPath":".\\obsolete.json"},"FutureField":{"Version":2}}
            """);
        var legacyBytes = File.ReadAllBytes(legacyFile);
        var fallbackRoot = Path.Combine(root, "legacy-destination");
        var fallback = new SettingsStore(fallbackRoot, legacyFile);
        var migrated = fallback.Load();
        Check(migrated.VoiceName == "Legacy fixture" && migrated.Hotkeys.Count == 4 && fallback.Warning is not null &&
              !Directory.Exists(fallbackRoot), "Legacy fallback must be read-only with a warning and defaults.");
        fallback.Save(migrated);
        Check(File.ReadAllBytes(legacyFile).SequenceEqual(legacyBytes) &&
              File.ReadAllText(fallback.ConfigPath).Contains("\"FutureField\""),
            "Explicit legacy migration must retain the source and unknown fields.");
        results.Add("Isolated legacy fallback/migration preserves the source and extension fields.");

        foreach (var malformed in new[] { "{", "null", "[]", "{\"Hotkeys\":false}" })
        {
            var badRoot = Path.Combine(root, "bad-config-" + Guid.NewGuid().ToString("N"));
            var file = WriteFixture(badRoot, "config.json", malformed);
            var bytes = File.ReadAllBytes(file);
            var bad = NewStore(badRoot);
            var defaults = bad.Load();
            Check(bad.Warning is not null, "Malformed config must produce a visible warning.");
            Throws<IOException>(() => bad.Save(defaults), "Malformed config must block Save.");
            Check(File.ReadAllBytes(file).SequenceEqual(bytes) && !File.Exists(Path.Combine(badRoot, "config-location.json")),
                "Malformed config was changed or a pointer was published.");
        }
        results.Add("Malformed JSON, null/array roots and invalid field types are preserved and block Save.");

        var badPointerRoot = Path.Combine(root, "bad-pointer");
        var badPointerFile = WriteFixture(badPointerRoot, "config-location.json", "{bad-pointer");
        var validFile = WriteFixture(badPointerRoot, "config.json", """{"VoiceName":"Keep me"}""");
        var validBytes = File.ReadAllBytes(validFile);
        var badPointer = NewStore(badPointerRoot);
        var badPointerSettings = badPointer.Load();
        Check(badPointerSettings.VoiceName == "Keep me" && badPointer.Warning is not null,
            "Malformed pointer must warn and read the default configuration.");
        Throws<IOException>(() => badPointer.Save(badPointerSettings), "Malformed pointer must block Save before config writes.");
        Check(File.ReadAllText(badPointerFile) == "{bad-pointer" && File.ReadAllBytes(validFile).SequenceEqual(validBytes),
            "Malformed pointer or valid source was overwritten.");
        results.Add("Malformed pointer fallback preserves both the pointer and original configuration.");

        var currentConfig = store.ConfigPath;
        var currentAudio = store.AudioExportRoot;
        var currentSettingsPath = settings.Paths.ConfigPath;
        var currentPointerBytes = File.ReadAllBytes(Path.Combine(roundTripRoot, "config-location.json"));
        Throws<ArgumentException>(() => store.UpdatePaths(settings, @".\config-location.json", @".\exports"),
            "The location pointer cannot be selected as configuration.");
        Throws<IOException>(() => store.UpdatePaths(settings, @".\new.json", @".\preferences\settings.json"),
            "Audio directory cannot name an existing file.");
        Throws<ArgumentException>(() => store.UpdatePaths(settings, @".\CON.json", @".\exports"), "Device paths must be rejected.");
        var malformedDestination = WriteFixture(roundTripRoot, "malformed-destination.json", "[");
        Throws<IOException>(() => store.UpdatePaths(settings, malformedDestination, @".\exports"),
            "Malformed migration destination must not be overwritten.");
        Check(store.ConfigPath == currentConfig && store.AudioExportRoot == currentAudio && settings.Paths.ConfigPath == currentSettingsPath &&
              File.ReadAllBytes(Path.Combine(roundTripRoot, "config-location.json")).SequenceEqual(currentPointerBytes) &&
              File.ReadAllText(malformedDestination) == "[", "Failed UpdatePaths changed active state or files.");
        results.Add("Invalid/malformed UpdatePaths inputs are rejected before changing settings or the pointer.");

        var bytesBeforeSave = File.ReadAllBytes(store.ConfigPath);
        settings.Language = "ja-JP";
        store.Save(settings);
        var backups = Directory.GetFiles(Path.GetDirectoryName(store.ConfigPath)!, "settings.json.*.bak");
        Check(backups.Any(file => File.ReadAllBytes(file).SequenceEqual(bytesBeforeSave)), "Atomic save did not retain a byte-exact backup.");
        Check(NewStore(roundTripRoot).Load().Language == "ja-JP" &&
              Directory.GetFiles(Path.GetDirectoryName(store.ConfigPath)!, "*.tmp").Length == 0,
            "Successful atomic save did not publish the new config or left a staging file.");
        results.Add("Atomic replacement publishes the new JSON and retains a byte-exact prior backup.");

        var requests = new AppSettings().Hotkeys;
        requests["ReadSelected"] = " alt + control + r ";
        requests["ReadClipboard"] = "Ctrl+Alt+R";
        requests["Stop"] = "Ctrl+Enter";
        var registered = new HashSet<(uint Modifiers, uint Key)>();
        var bindings = WindowsIntegration.ResolveHotkeys(requests, (_, modifiers, key) =>
        {
            Check((modifiers & 0x4000) != 0, "Native registration must suppress autorepeat.");
            Check(registered.Add((modifiers, key)), "Duplicate native registration was attempted.");
            return true;
        }, out var warning);
        Check(bindings.Count == 4 && bindings["ReadSelected"] == "Ctrl+Alt+R" && bindings["ReadClipboard"] == "Ctrl+Alt+C" &&
              bindings["Stop"] == "Ctrl+Alt+S" && warning.Contains("ReadClipboard") && warning.Contains("Stop"),
            "Duplicate/invalid hotkeys must warn and use distinct legacy fallbacks.");
        var attempts = new Dictionary<int, int>();
        var fallbacks = WindowsIntegration.ResolveHotkeys(new AppSettings().Hotkeys, (id, _, _) =>
        {
            attempts[id] = attempts.GetValueOrDefault(id) + 1;
            return attempts[id] == 2;
        }, out var fallbackWarning);
        Check(fallbacks["ReadSelected"] == "Ctrl+Shift+R" && fallbacks["ReadClipboard"] == "Ctrl+Shift+F10" &&
              fallbacks["Stop"] == "Ctrl+Shift+F11" && fallbacks["Quit"] == "Ctrl+Shift+F12" && fallbackWarning.Length > 0,
            "Legacy fallback ordering changed.");
        var unavailable = WindowsIntegration.ResolveHotkeys(new AppSettings().Hotkeys, (_, _, _) => false, out var unavailableWarning);
        Check(unavailable.Count == 0 && new AppSettings().Hotkeys.Keys.All(unavailableWarning.Contains),
            "Unavailable hotkeys must report every failed action without claiming an active binding.");
        results.Add("Pure hotkey checks cover normalization, invalid/duplicate requests, fallback order, failure and autorepeat flags.");
        CheckSelectionTargets();
        results.Add("Pure selection filtering rejects desktop/taskbar/overflow classes and their roots, retaining real Explorer windows.");
        CheckStartupClassification();
        results.Add("Pure startup classification covers missing/unreadable links, normalized current paths, legacy PowerShell, other executables and malformed paths.");
        results.Add("Synthetic fixtures retained at: " + root);
        return results.AsReadOnly();
    }

    private static SettingsStore NewStore(string root) => new(root, Path.Combine(root, "missing-synthetic-legacy.json"));

    private static void CheckSelectionTargets()
    {
        foreach (var shellClass in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
                     "TopLevelWindowForOverflowXamlIsland", "Progman", "WorkerW", "DV2ControlHost", "#32768" })
        {
            Check(!WindowsIntegration.IsSelectionTargetMetadata(200, 100, false, shellClass, "OtherRoot"),
                "A shell foreground window must not replace the remembered selection target.");
            Check(!WindowsIntegration.IsSelectionTargetMetadata(200, 100, false, "Edit", shellClass.ToLowerInvariant()),
                "A child of a shell root must be rejected, ignoring class-name casing.");
        }
        foreach (var realClass in new[] { "CabinetWClass", "ExploreWClass", "Notepad", "Chrome_WidgetWin_1", "#32770" })
            Check(WindowsIntegration.IsSelectionTargetMetadata(200, 100, false, "Edit", realClass),
                "Real external windows, including Explorer and dialogs, must remain selectable.");
        Check(!WindowsIntegration.IsSelectionTargetMetadata(100, 100, false, "Edit", "Application") &&
              !WindowsIntegration.IsSelectionTargetMetadata(0, 100, false, "Edit", "Application") &&
              !WindowsIntegration.IsSelectionTargetMetadata(200, 100, true, "UnknownDesktop", "UnknownDesktop") &&
              !WindowsIntegration.IsSelectionTargetMetadata(200, 100, false, "Edit", ""),
            "Own process, invalid process, desktop handles and unreadable classes must be rejected.");
    }

    private static void CheckStartupClassification()
    {
        const string executable = @"C:\Apps\SpeakFlow\SpeakFlow.exe";
        Check(WindowsIntegration.ClassifyStartupRegistration(false, false, null, null, executable) == StartupRegistration.Missing,
            "Absent link must be Missing.");
        Check(WindowsIntegration.ClassifyStartupRegistration(true, false, executable, "--minimized", executable) == StartupRegistration.Unreadable,
            "An unreadable link must not be classified by partial data.");
        foreach (var path in new[] { executable, @"c:\apps\speakflow\SPEAKFLOW.EXE", @"C:\Apps\SpeakFlow\sub\..\SpeakFlow.exe",
                     "C:/Apps/SpeakFlow/./SpeakFlow.exe", @"\\?\C:\Apps\SpeakFlow\SpeakFlow.exe" })
            Check(WindowsIntegration.ClassifyStartupRegistration(true, true, path, "  --minimized  ", executable) == StartupRegistration.Current,
                "Equivalent normalized paths and the sole minimized argument must be Current.");
        foreach (var path in new[] { @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
                     @"C:\OldSpeakFlow\SpeakFlow.exe", @"C:\Apps\SpeakFlow\Other.exe" })
            Check(WindowsIntegration.ClassifyStartupRegistration(true, true, path, "--minimized", executable) == StartupRegistration.Other,
                "Legacy PowerShell and different executable paths must be Other.");
        foreach (var args in new string?[] { null, "", "-NoProfile -File old.ps1", "--minimized --extra", "--MINIMIZED" })
            Check(WindowsIntegration.ClassifyStartupRegistration(true, true, executable, args, executable) == StartupRegistration.Other,
                "Missing or different arguments must not claim the current startup registration.");
        foreach (var path in new string?[] { null, "", @"SpeakFlow.exe", @"C:SpeakFlow.exe", "C:\\bad\0\\SpeakFlow.exe",
                     @"C:\Apps\*.exe", @"C:\Apps\SpeakFlow.exe:stream", @"C:\Apps\CON.exe", @"C:\Apps.\SpeakFlow.exe", "\"C:\\Apps\\SpeakFlow.exe\"" })
            Check(WindowsIntegration.ClassifyStartupRegistration(true, true, path, "--minimized", executable) == StartupRegistration.Unreadable,
                "Malformed or ambiguous target paths must be Unreadable.");
        Check(WindowsIntegration.ClassifyStartupRegistration(true, true, executable, "--minimized", null) == StartupRegistration.Unreadable,
            "Unavailable current executable identity must not be reported as Current.");
        Check(WindowsIntegration.ClassifyStartupRegistration(true, true, @"\\?\UNC\server\share\SpeakFlow.exe", "--minimized",
                  @"\\server\share\SpeakFlow.exe") == StartupRegistration.Current,
            "Extended UNC and regular UNC paths must compare consistently without accessing the share.");
    }

    private static string WriteFixture(string root, string name, string json)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(new UTF8Encoding(false).GetBytes(json));
        return path;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Windows service self-test: " + message);
    }

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Windows service self-test: " + message);
    }
}

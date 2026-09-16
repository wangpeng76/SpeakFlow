using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SpeakFlow.Services;
using Forms = System.Windows.Forms;

namespace SpeakFlow;

internal static class PlaybackSpeedChecks
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(MainWindow window, string name, object value) =>
        typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(window, value);
    private static T Get<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(window)!;
    private static void Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(window, null);

    internal static void ConfigurationAndControls(string root)
    {
        var store = new SettingsStore(root, Path.Combine(root, "unused-legacy.json"));
        var window = new MainWindow(store);
        try
        {
            // Constructor and UI synchronization must not save defaults over a user's choice.
            Require(!Directory.Exists(root), "Constructing a window wrote configuration");
            var saved = new AppSettings { PlaybackSpeed = 1.75 };
            store.Save(saved);
            var loaded = new SettingsStore(root, Path.Combine(root, "unused-legacy.json")).Load();
            Set(window, "_settings", loaded);
            Set(window, "_syncing", true);
            window.PlaybackSpeedChoice.SelectedValue = loaded.PlaybackSpeed;
            Set(window, "_syncing", false);
            Set(window, "_initialized", true);
            window.PlaybackSpeedChoice.IsEnabled = true;
            Require((double)window.PlaybackSpeedChoice.SelectedValue == 1.75, "Restart lost the saved selection");
            var tray = new Forms.NotifyIcon();
            Set(window, "_tray", tray);
            foreach (string language in new[] { "zh-CN", "zh-TW", "en-US", "ja-JP" })
            {
                UiText.Apply(language);
                Invoke(window, "RefreshTrayMenu");
                var localizedMenu = tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>()
                    .SingleOrDefault(item => item.Text == UiText.Get("PlaybackSpeed"));
                Require(localizedMenu?.DropDownItems.Count == AppSettings.PlaybackSpeeds.Count,
                    "Tray speed menu is missing or not localized: " + language);
            }
            UiText.Apply("zh-CN");
            Invoke(window, "RefreshTrayMenu");
            var speedMenu = tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>()
                .Single(item => item.Text == UiText.Get("PlaybackSpeed"));
            var trayRate = speedMenu.DropDownItems.OfType<Forms.ToolStripMenuItem>()
                .Single(item => item.Tag is double rate && rate == 1.25);
            trayRate.PerformClick();
            Require(store.Load().PlaybackSpeed == 1.25 && Get<WindowsAudioPlayer>(window, "_player").Speed == 1.25 &&
                (double)window.PlaybackSpeedChoice.SelectedValue == 1.25 && trayRate.Checked &&
                speedMenu.DropDownItems.OfType<Forms.ToolStripMenuItem>().Count(item => item.Checked) == 1,
                "Tray speed selection did not apply, persist, or synchronize the controls");
            Set(window, "_busy", true);
            foreach (double rate in AppSettings.PlaybackSpeeds)
            {
                window.PlaybackSpeedChoice.SelectedValue = rate;
                Require(store.Load().PlaybackSpeed == rate && Get<WindowsAudioPlayer>(window, "_player").Speed == rate,
                    "Changing speed while busy did not apply or persist");
            }
            // A malformed isolated destination exercises the real handler's save-failure path.
            var badRoot = Path.Combine(root, "bad-config");
            Directory.CreateDirectory(badRoot);
            string badFile = Path.Combine(badRoot, "config.json");
            File.WriteAllText(badFile, "{broken");
            // Use a separate window so readonly store ownership is not bypassed.
            var badStore = new SettingsStore(badRoot, Path.Combine(badRoot, "unused-legacy.json"));
            var badWindow = new MainWindow(badStore);
            try
            {
                Set(badWindow, "_settings", badStore.Load());
                Set(badWindow, "_initialized", true);
                badWindow.PlaybackSpeedChoice.SelectedValue = 1.5;
                Require(Get<AppSettings>(badWindow, "_settings").PlaybackSpeed == 1.5 &&
                    Get<WindowsAudioPlayer>(badWindow, "_player").Speed == 1.5, "Save failure reverted session speed");
                Require(badWindow.NoticeText.Text.StartsWith(UiText.Get("PlaybackSpeedSaveFailed")), "Save failure is not explained");
                Require(File.ReadAllText(badFile) == "{broken", "Bad configuration was overwritten");
            }
            finally { badWindow.PrepareExit(); badWindow.Close(); }
        }
        finally { window.PrepareExit(); window.Close(); }
    }

    // Opt-in integration test plays synthetic audio. Loading is excluded from timing.
    internal static async Task PlaybackAsync(string root, string file)
    {
        var store = new SettingsStore(root, Path.Combine(root, "unused-legacy.json"));
        var window = new MainWindow(store);
        var player = Get<WindowsAudioPlayer>(window, "_player");
        using var operation = new CancellationTokenSource();
        Set(window, "_initialized", true);
        Set(window, "_operation", operation);
        window.PlaybackSpeedChoice.IsEnabled = true;
        var measurements = new List<object>();
        try
        {
            foreach (double initialRate in new[] { 1.0, 2.0 })
            {
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Set(window, "_playback", ended);
                EventHandler onOpened = (_, _) => opened.TrySetResult();
                player.Opened += onOpened;
                try
                {
                    window.PlaybackSpeedChoice.SelectedValue = initialRate;
                    Directory.CreateDirectory(root);
                    string playbackFile = Path.Combine(root, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
                    File.Copy(file, playbackFile);
                    player.Open(new Uri(playbackFile));
                    await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(player.Speed == initialRate, "Opening a file lost the selected speed");
                    player.Play();
                    await Task.Delay(350);
                    var source = player.Source;
                    TimeSpan position = player.Position;
                    double nextRate = initialRate == 1.0 ? 2.0 : 1.0;
                    window.PlaybackSpeedChoice.SelectedValue = nextRate;
                    Require(player.Source == source && Math.Abs((player.Position - position).TotalMilliseconds) < 180,
                        "Live speed change reopened or jumped the audio");
                    // The native renderer drains a short queued buffer at the old rate.
                    // Measure steady-state advancement after that transition, not across it.
                    await Task.Delay(350);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    TimeSpan start = player.Position;
                    float peak = 0;
                    while (clock.Elapsed.TotalMilliseconds < 500)
                    {
                        peak = Math.Max(peak, AudioSessionMeter.Peak());
                        await Task.Delay(25);
                    }
                    double progressed = (player.Position - start).TotalSeconds / clock.Elapsed.TotalSeconds;
                    measurements.Add(new { initialRate, nextRate, progressed, peak });
                    Require(peak > 0.0001, "No audio output after the live speed change");
                    Require(Math.Abs(progressed - nextRate) < 0.4,
                        $"Playback position did not advance at the new speed: initial={initialRate}, selected={window.PlaybackSpeedChoice.SelectedValue}, actual={player.Speed}, expected={nextRate}, measured={progressed}, start={start}, end={player.Position}, elapsed={clock.Elapsed}");
                    await ended.Task.WaitAsync(TimeSpan.FromSeconds(20));
                    Require(player.NaturalDuration > TimeSpan.Zero, "Player did not identify the audio duration");
                }
                finally { player.Opened -= onOpened; player.Close(); }
            }
            // Stop an active session, immediately reopen, then exit with audio still active.
            player.Open(new Uri(file));
            player.Play();
            window.StopOperation();
            Require(operation.IsCancellationRequested && player.Source == null, "Stop failed after speed changes");
            var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.Failed += ex => error.TrySetResult(ex);
            player.Open(new Uri(Path.Combine(root, "missing-file.wav")));
            player.Play();
            await error.Task.WaitAsync(TimeSpan.FromSeconds(10));
            player.Close();
            var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.Opened += (_, _) => recovered.TrySetResult();
            player.Open(new Uri(file));
            player.Play();
            await recovered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await window.CancelAndDrainAsync(TimeSpan.FromSeconds(2));
            Require(player.Source == null, "Exit failed to release the active source");
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            File.WriteAllText(Path.Combine(root, "live-speed-results.json"), System.Text.Json.JsonSerializer.Serialize(measurements));
        }
        finally { window.PrepareExit(); window.Close(); }
    }

    internal static async Task WorkflowAsync(string root, VoiceInfo voice)
    {
        var store = new SettingsStore(root, Path.Combine(root, "unused-legacy.json"));
        var window = new MainWindow(store);
        var player = Get<WindowsAudioPlayer>(window, "_player");
        const string sample = "SpeakFlow playback speed and export verification.";
        var choiceType = typeof(MainWindow).GetNestedType("VoiceChoice", BindingFlags.NonPublic)!;
        Set(window, "_selected", Activator.CreateInstance(choiceType, voice)!);
        Set(window, "_initialized", true);
        window.PlaybackSpeedChoice.IsEnabled = true;
        Task Read(string? export = null) => (Task)typeof(MainWindow).GetMethod("RunSpeechAsync", PrivateInstance)!
            .Invoke(window, new object?[] { sample, export })!;
        try
        {
            window.PlaybackSpeedChoice.SelectedValue = 2.0;
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.Opened += (_, _) => opened.TrySetResult();
            Task reading = Read();
            // A speed choice made during synthesis must be the one used when playback starts.
            window.PlaybackSpeedChoice.SelectedValue = 1.5;
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Require(player.Speed == 1.5 && window.PlaybackSpeedChoice.IsEnabled, "Preparing speech lost the new speed or locked the control");
            window.StopOperation();
            await reading.WaitAsync(TimeSpan.FromSeconds(3));
            Require(window.StatusText.Text == UiText.Get("Stopped"), "Stopping the actual reading workflow failed");
            await window.CaptureSelectionAsync(_ => Task.FromResult(sample)).WaitAsync(TimeSpan.FromSeconds(20));
            Require(window.StatusText.Text == UiText.Get("Completed") && player.Source == null,
                "Restarting from the selection workflow failed or retained the player");

            var durations = new List<double>();
            foreach (double speed in new[] { 1.0, 2.0 })
            {
                window.PlaybackSpeedChoice.SelectedValue = speed;
                string export = Path.Combine(root, $"export-{speed:0}" + SpeechService.ExtensionFor(voice));
                await Read(export).WaitAsync(TimeSpan.FromSeconds(15));
                Require(window.StatusText.Text == UiText.Get("Saved") && player.Source == null, "Export unexpectedly started playback or failed");
                using var inspect = new WindowsAudioPlayer();
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                inspect.Opened += (_, _) => ready.TrySetResult();
                inspect.Failed += error => ready.TrySetException(error);
                inspect.Open(new Uri(export));
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                durations.Add(inspect.NaturalDuration.TotalSeconds);
            }
            Require(durations[0] > 1 && Math.Abs(durations[0] - durations[1]) < 0.2,
                "Playback speed changed exported speech duration");
            File.WriteAllText(Path.Combine(root, "export-durations.json"), System.Text.Json.JsonSerializer.Serialize(durations));
        }
        finally { window.PrepareExit(); window.Close(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpeakFlow.Services;

namespace SpeakFlow;

internal static class SelfTests
{
    internal static async Task<int> RunAsync(string[] args)
    {
        string root;
        string reportPath;
        try
        {
            string? artifacts = PathOption(args, "--artifacts-dir");
            string? report = PathOption(args, "--report");
            root = artifacts == null
                ? Path.Combine(AppContext.BaseDirectory, "verification", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"))
                : Path.GetFullPath(artifacts);
            reportPath = report == null ? Path.Combine(root, "results.json") : Path.GetFullPath(report);
            if (artifacts != null)
            {
                if (File.Exists(root) || (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()))
                    throw new IOException($"Test artifacts directory is not empty; existing files were preserved. Confirm cleanup before retrying: {root}");
                if (File.Exists(reportPath))
                    throw new IOException($"Test report already exists; existing file was preserved: {reportPath}");
            }
            Directory.CreateDirectory(root);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        var checks = new List<object>();
        int failures = 0;
        void Check(string name, Action action)
        {
            try { action(); checks.Add(new { name, result = "PASS" }); }
            catch (Exception ex) { failures++; checks.Add(new { name, result = "FAIL", error = ex.ToString() }); }
        }
        async Task AsyncCheck(string name, Func<Task> action)
        {
            try { await action(); checks.Add(new { name, result = "PASS" }); }
            catch (Exception ex) { failures++; checks.Add(new { name, result = "FAIL", error = ex.ToString() }); }
        }
        Check("configuration format and portable path rules", SettingsStore.SelfTest);
        await AsyncCheck("HelloModel local TTS API discovery, WAV, authentication, cancellation and loopback protection", HelloModelSpeechChecks.RunAsync);
        if (args.Contains("--hellomodel-live-test"))
            await AsyncCheck("HelloModel live Chinese and English WAV generation", async () =>
            {
                string key = Environment.GetEnvironmentVariable("SPEAKFLOW_TEST_API_KEY") ?? throw new InvalidOperationException("Test key not supplied.");
                var evidence = await HelloModelSpeechChecks.RunLiveAsync(root, key);
                File.WriteAllText(Path.Combine(root, "hellomodel-live.json"), JsonSerializer.Serialize(evidence));
                var testRoot = Path.Combine(root, "desktop-local-settings");
                Directory.CreateDirectory(testRoot);
                var window = new MainWindow(new SettingsStore(testRoot, Path.Combine(testRoot, "legacy.json")));
                try
                {
                    window.HelloModelUrlBox.Text = Environment.GetEnvironmentVariable("SPEAKFLOW_TEST_ENDPOINT") ?? HelloModelSpeechClient.DefaultEndpoint;
                    window.HelloModelKeyBox.Password = key;
                    await window.UpdateHelloModelVoicesAsync(false);
                    window.VoiceFilter.SelectedIndex = 3;
                    if (window.VoiceList.Items.Count != 5) throw new Exception("Desktop voice filter count mismatch.");
                    window.VoiceList.SelectedIndex = 0;
                    string output = Path.Combine(root, "desktop-export.wav");
                    await window.RunSpeechAsync("Welcome to SpeakFlow.", output);
                    if (!File.Exists(output) || new FileInfo(output).Length <= 44) throw new Exception("Desktop export failed.");
                    window.HelloModelKeyBox.Password = "";
                    await window.UpdateHelloModelVoicesAsync(false);
                    if (window.VoiceList.Items.Count != 0 || window.VoiceList.SelectedItem != null)
                        throw new Exception("Unavailable local voices must not silently switch to Edge.");
                }
                finally { window.PrepareExit(); window.Close(); }
            });
        Check("Edge binary frames, completion, SSML escaping, timestamp hash", EdgeSpeechClient.ValidateProtocol);
        Check("hotkey normalization", () =>
        {
            if (WindowsIntegration.NormalizeHotkey(" ctrl + alt + r ") != "Ctrl+Alt+R") throw new Exception("Normalization mismatch");
            foreach (string invalid in new[] { "R", "Ctrl+", "Ctrl+F99", "Ctrl+Alt+Bogus" })
            {
                try { WindowsIntegration.NormalizeHotkey(invalid); }
                catch (ArgumentException) { continue; }
                catch (FormatException) { continue; }
                throw new Exception("Accepted invalid hotkey " + invalid);
            }
        });
        Check("configuration roundtrip and pointer migration", () => WindowsServiceChecks.Run(Path.Combine(root, "configuration")));
        Check("playback speed persistence, busy controls and save failure", () => PlaybackSpeedChecks.ConfigurationAndControls(Path.Combine(root, "playback-settings")));
        await AsyncCheck("localized WPF pages and rendering", async () =>
        {
            var window = new MainWindow();
            try
            {
                if (window.Background is not SolidColorBrush surface || surface.Color != Color.FromRgb(23, 24, 25)) throw new Exception("Window failed to apply dark theme");
                if (window.Foreground is not SolidColorBrush text || text.Color != Color.FromRgb(242, 240, 234)) throw new Exception("Window text contrast regression");
                var rootElement = (FrameworkElement)window.Content;
                foreach (string language in new[] { "zh-CN", "zh-TW", "en-US", "ja-JP" })
                {
                    UiText.Apply(language);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    foreach (string page in new[] { "ReadPage", "VoicesPage", "HotkeysPage", "SettingsPage", "OnlinePrivacy", "PlaybackSpeed", "PlaybackSpeedHint", "PlaybackSpeedSaveFailed" })
                        if (UiText.Get(page) == page) throw new Exception("Missing translation " + language + ":" + page);
                    foreach (var size in new[] { new Size(1180, 750), new Size(960, 620) })
                    {
                        rootElement.Measure(size);
                        rootElement.Arrange(new Rect(size));
                        rootElement.UpdateLayout();
                        foreach (FrameworkElement control in new FrameworkElement[] { window.PlaybackSpeedChoice, window.PlayButton, window.SelectedButton, window.ClipboardButton, window.ExportButton })
                        {
                            var bounds = control.TransformToAncestor(rootElement).TransformBounds(new Rect(control.RenderSize));
                            if (bounds.Left < 0 || bounds.Right > size.Width + 1 || bounds.Bottom > size.Height + 1)
                                throw new Exception($"Bottom control is clipped: {language}:{control.Name}, bounds={bounds}, size={size}");
                        }
                        foreach (double dpi in new[] { 96.0, 192.0 })
                        {
                            var target = new RenderTargetBitmap((int)(size.Width * dpi / 96), (int)(size.Height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                            target.Render(rootElement);
                            var png = new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(target));
                            using var output = File.Create(Path.Combine(root, $"studio-{language}-{size.Width}-{dpi}.png"));
                            png.Save(output);
                        }
                    }
                }
                rootElement.Measure(new Size(960, 620));
                rootElement.Arrange(new Rect(0, 0, 960, 620));
                rootElement.UpdateLayout();
                if (window.Editor.ActualHeight <= 80 || window.VoiceList.ActualHeight <= 80) throw new Exception("Minimum-size layout collapsed");
                UiText.Apply("zh-CN");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        Check("voice library filtering, compact inputs and localized third-party heading", () =>
        {
            var window = new MainWindow();
            try
            {
                var choiceType = typeof(MainWindow).GetNestedType("VoiceChoice", BindingFlags.NonPublic)!;
                var voicesField = typeof(MainWindow).GetField("_voices", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var choices = (System.Collections.IList)voicesField.GetValue(window)!;
                foreach (var voice in new[]
                {
                    new VoiceInfo("local", "Local Alpha", "SAPI", "en-US", "Male", "local"),
                    new VoiceInfo("edge", "Edge Bravo", "Edge", "en-US", "Female", "edge"),
                    new VoiceInfo("third", "Third Alpha", HelloModelSpeechClient.Engine, "zh-CN", "Male", "third")
                })
                    choices.Add(Activator.CreateInstance(choiceType, voice)!);
                window.LibraryFilter.SelectedIndex = 3;
                if (window.LibraryList.Items.Count != 1 || window.VoiceList.Items.Count != 3)
                    throw new Exception("Library and studio filters are not independent.");
                window.VoiceSearch.Text = "Bravo";
                if (window.LibraryList.Items.Count != 0) throw new Exception("Search and category filters must intersect.");
                window.LibraryFilter.SelectedIndex = 2;
                if (window.LibraryList.Items.Count != 1) throw new Exception("Edge category and search failed.");
                window.VoiceSearch.Text = "";
                window.LibraryFilter.SelectedIndex = 0;
                if (window.LibraryList.Items.Count != 3) throw new Exception("All voices filter failed.");
                window.VoiceFilter.SelectedIndex = 1;
                if (window.VoiceList.Items.Count != 1 || window.LibraryList.Items.Count != 3)
                    throw new Exception("Studio filter changed the library.");
                if (window.VoiceSearch.MinHeight != window.LibraryFilter.MinHeight ||
                    window.HelloModelKeyBox.MinHeight != window.VoiceSearch.MinHeight ||
                    window.VoiceSearch.Padding.Left != window.HelloModelKeyBox.Padding.Left)
                    throw new Exception("Compact form controls do not align.");
                if (window.Editor.VerticalContentAlignment != VerticalAlignment.Stretch)
                    throw new Exception("Multiline editor must retain its full height.");
                foreach (string language in new[] { "zh-CN", "zh-TW", "en-US", "ja-JP" })
                {
                    UiText.Apply(language);
                    if (UiText.Get("HelloModelConnection").Contains("HelloModel", StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Third-party connection heading still contains HelloModel.");
                }
                UiText.Apply("zh-CN");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        Check("desktop chrome uses compact controls and no duplicate tray action", () =>
        {
            var window = new MainWindow();
            try
            {
                var rootGrid = (Grid)window.Content;
                var contentGrid = rootGrid.Children.OfType<Grid>().Single(child => Grid.GetColumn(child) == 1);
                var titleBarDivider = rootGrid.Children.OfType<Border>().SingleOrDefault(border =>
                    border.Height == 1 && border.VerticalAlignment == VerticalAlignment.Top && Grid.GetColumnSpan(border) == 2);
                if (titleBarDivider == null) throw new Exception("Native title bar is missing its bottom divider");
                var sidebar = rootGrid.Children.OfType<Border>().Single(border => Grid.GetColumn(border) == 0 && double.IsNaN(border.Height));
                var sidebarGrid = (Grid)sidebar.Child;
                if (sidebarGrid.Children[0] is not StackPanel) throw new Exception("Unexpected divider remains below the logo");
                if (contentGrid.Children[0] is not Grid) throw new Exception("Unexpected divider remains below the page heading");
                window.Measure(new Size(1180, 790));
                window.Arrange(new Rect(0, 0, 1180, 790));
                window.UpdateLayout();
                if (Descendants(window).OfType<Button>().Any(button => Equals(button.ToolTip, UiText.Get("HideTray"))))
                    throw new Exception("Duplicate hide-to-tray button is still visible in the header");
                var scrollStyle = (Style)window.FindResource(typeof(ScrollBar));
                object? width = scrollStyle.Setters.OfType<Setter>().FirstOrDefault(setter => setter.Property == FrameworkElement.WidthProperty)?.Value;
                if (width is not double pixels || pixels != 7)
                    throw new Exception("Scrollbar is not the balanced 7px target");
                if (window.VoiceList.Margin.Right != -15 || window.VoiceList.Padding.Right != 13)
                    throw new Exception("Reading-page scrollbar is not docked without changing card width");
                if (window.LibraryList.Margin.Right != -30 || window.LibraryList.Padding.Right != 28)
                    throw new Exception("Voice-library scrollbar is not docked to the page edge");
                var scrollProbe = new ScrollViewer
                {
                    Style = (Style)window.FindResource(typeof(ScrollViewer)),
                    Width = 100,
                    Height = 100,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                    Content = new Border { Height = 500 }
                };
                scrollProbe.Measure(new Size(100, 100));
                scrollProbe.Arrange(new Rect(0, 0, 100, 100));
                scrollProbe.ApplyTemplate();
                scrollProbe.UpdateLayout();
                var verticalBars = Descendants(scrollProbe).OfType<ScrollBar>()
                    .Where(bar => bar.Orientation == Orientation.Vertical).ToArray();
                if (verticalBars.Length == 0 || verticalBars.Any(bar => Math.Abs(bar.ActualWidth - 7) > 0.5))
                    throw new Exception("Rendered scrollbar is not 7px: " + string.Join(", ", verticalBars.Select(bar => $"{bar.Name}={bar.ActualWidth:0.##}/{bar.Width:0.##}")));
                if (!ReferenceEquals(LogicalTreeHelper.GetParent(window.SelectedButton), LogicalTreeHelper.GetParent(window.ExportButton)) ||
                    !ReferenceEquals(LogicalTreeHelper.GetParent(window.ClipboardButton), LogicalTreeHelper.GetParent(window.ExportButton)))
                    throw new Exception("Reading actions are not grouped in the bottom command bar");
                if (Descendants(window).OfType<Button>().Any(button => button.Name == "StopButton"))
                    throw new Exception("A separate stop button still exists");
                if (window.PlayButtonContent.Visibility != Visibility.Visible || window.StopButtonContent.Visibility != Visibility.Collapsed)
                    throw new Exception("Idle transport button should show Play");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        await AsyncCheck("hidden reading uses a quiet bottom progress overlay", async () =>
        {
            var window = new MainWindow();
            try
            {
                UiText.Apply("zh-CN");
                window.Hide();
                var captureStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task capture = window.CaptureSelectionAsync(async token =>
                {
                    captureStarted.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(5), token);
                    return "unused";
                });
                await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
                var overlayField = typeof(MainWindow).GetField("_loadingOverlay", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new Exception("Custom bottom progress overlay is missing");
                if (overlayField.GetValue(window) is not Window overlay || !overlay.IsVisible)
                    throw new Exception("Hidden selection did not show the bottom progress overlay");
                if (overlay.ShowActivated || overlay.ShowInTaskbar || !overlay.Topmost || overlay.WindowStyle != WindowStyle.None)
                    throw new Exception("Progress overlay is not quiet, borderless, and non-activating");
                if (!Descendants(overlay).OfType<ProgressBar>().Any(progress => progress.IsIndeterminate && progress.Visibility == Visibility.Visible))
                    throw new Exception("Progress overlay has no active indeterminate progress bar");
                if (!Descendants(overlay).OfType<TextBlock>().Any(text => text.Text == "正在读取选中文字…"))
                    throw new Exception("Selection progress copy is incorrect");
                typeof(MainWindow).GetMethod("SetStatus", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, new object[] { "Generating" });
                string[] copy = Descendants(overlay).OfType<TextBlock>().Select(text => text.Text).ToArray();
                if (!copy.Contains("正在准备朗读…") || copy.Any(text => text.Contains("音频") || text.Contains("MP3", StringComparison.OrdinalIgnoreCase)))
                    throw new Exception("Reading progress exposes audio-generation internals: " + string.Join(" | ", copy));
                window.StopOperation();
                await capture.WaitAsync(TimeSpan.FromSeconds(1));
                if (overlay.IsVisible) throw new Exception("Progress overlay stayed visible after Stop");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        using var service = new SpeechService();
        await AsyncCheck("stop cancels selection before synthesis", async () =>
        {
            var window = new MainWindow();
            try
            {
                var capture = window.CaptureSelectionAsync(async token =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), token);
                    return "This must never reach synthesis after Stop.";
                });
                if (!window.PlayButton.IsEnabled || window.PlayButtonContent.Visibility != Visibility.Collapsed || window.StopButtonContent.Visibility != Visibility.Visible)
                    throw new Exception("Selection did not turn the primary transport into Stop");
                if (!window.VoiceList.IsEnabled || window.VoiceList.IsHitTestVisible)
                    throw new Exception("Voice list should retain its dark enabled rendering while interaction is locked");
                window.StopOperation();
                await capture.WaitAsync(TimeSpan.FromSeconds(1));
                if (window.StatusText.Text != UiText.Get("Stopped") || window.StopButtonContent.Visibility == Visibility.Visible) throw new Exception("Selection cancellation UI state is incorrect");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        await AsyncCheck("invalid selection leaves no stale busy status", async () =>
        {
            var window = new MainWindow();
            try
            {
                foreach (string text in new[] { "", new string('x', 2001), "No voice selected" })
                {
                    await window.CaptureSelectionAsync(_ => Task.FromResult(text));
                    if (window.StatusText.Text == UiText.Get("ReadingSelection") || window.StopButtonContent.Visibility == Visibility.Visible || !window.VoiceList.IsEnabled)
                        throw new Exception("Invalid selection retained its busy state");
                    if (window.NoticeBar.Visibility != Visibility.Visible) throw new Exception("Missing validation notice");
                }
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        Check("session ending drains cancelled selection cleanup", () =>
        {
            var window = new MainWindow();
            bool restored = false;
            try
            {
                var capture = window.CaptureSelectionAsync(async token =>
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(10), token); return "unused"; }
                    finally { await Task.Delay(30); restored = true; }
                });
                App.DrainForSessionEnd(window);
                if (!restored || !capture.IsCompleted || window.StopButtonContent.Visibility == Visibility.Visible)
                    throw new Exception("Shutdown failed to drain dispatcher-bound cleanup");
            }
            finally { window.PrepareExit(); window.Close(); }
        });
        IReadOnlyList<VoiceInfo> voices = Array.Empty<VoiceInfo>();
        await AsyncCheck("enumerate local and 23 Edge voices", async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            voices = await service.GetVoicesAsync(timeout.Token);
            if (voices.Count(v => v.Engine == "Edge") != 23) throw new Exception("Edge voice list regression");
            if (voices.Select(v => v.Key).Distinct().Count() != voices.Count) throw new Exception("Duplicate voice keys");
            if (!voices.Any(v => v.Engine != "Edge")) throw new Exception("No local voices available on test machine");
        });
        foreach (string engine in new[] { "SAPI", "OneCore" })
        {
            var voice = voices.FirstOrDefault(v => v.Engine == engine);
            if (voice == null) { checks.Add(new { name = engine + " offline WAV", result = "SKIP", reason = "No installed voice for this engine" }); continue; }
            await AsyncCheck(engine + " offline WAV contains PCM audio", async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                byte[] audio = await service.SynthesizeAsync("SpeakFlow desktop verification.", voice, timeout.Token);
                if (audio.Length <= 1000 || Encoding.ASCII.GetString(audio, 0, 4) != "RIFF" || Encoding.ASCII.GetString(audio, 8, 4) != "WAVE") throw new Exception("Invalid or empty WAV");
                if (SpeechService.ExtensionFor(voice) != ".wav") throw new Exception("Wrong export extension");
                await File.WriteAllBytesAsync(Path.Combine(root, engine + "-test.wav"), audio);
                if (args.Contains("--playback-test"))
                    await PlaybackSpeedChecks.PlaybackAsync(Path.Combine(root, engine + "-playback"), Path.Combine(root, engine + "-test.wav"));
            });
            await AsyncCheck(engine + " cancellation while generating", async () =>
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
                try { await service.SynthesizeAsync(string.Concat(Enumerable.Repeat("This is a cancellation verification sentence. ", 40)), voice, stop.Token); }
                catch (OperationCanceledException) { return; }
                throw new Exception("Speech completed without honoring cancellation");
            });
        }
        if (args.Contains("--playback-test") && voices.FirstOrDefault(v => v.Engine == "SAPI") is { } workflowVoice)
            await AsyncCheck("reading, selection restart and original-speed export", () =>
                PlaybackSpeedChecks.WorkflowAsync(Path.Combine(root, "reading-workflow"), workflowVoice));
        if (args.Contains("--online-test"))
        {
            foreach (var sample in new[]
            {
                (Id: "zh-CN-XiaoxiaoNeural", Text: "这是 SpeakFlow 桌面版的语音测试。", File: "Edge-test.mp3"),
                (Id: "zh-CN-YunxiNeural", Text: "这是 SpeakFlow 桌面版的语音测试。", File: "Edge-Yunxi-test.mp3"),
                (Id: "en-US-AriaNeural", Text: "This is a SpeakFlow desktop speech test.", File: "Edge-Aria-test.mp3")
            })
            {
                var voice = voices.FirstOrDefault(v => v.Key == $"Edge|{sample.Id}");
                await AsyncCheck($"Edge {sample.Id} synthetic text MP3", async () =>
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    byte[] audio = await service.SynthesizeAsync(sample.Text, voice ?? throw new Exception("Missing test voice"), timeout.Token);
                    if (audio.Length < 1000) throw new Exception("Empty MP3");
                    var audioPath = Path.Combine(root, sample.File);
                    await File.WriteAllBytesAsync(audioPath, audio);
                    if (args.Contains("--playback-test"))
                        await PlaybackSpeedChecks.PlaybackAsync(Path.Combine(root, $"Edge-playback-{sample.Id}"), audioPath);
                });
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { failures, artifacts = root, checks }, new JsonSerializerOptions { WriteIndented = true }));
        return failures == 0 ? 0 : 1;
    }

    private static string? PathOption(string[] args, string option)
    {
        int index = Array.IndexOf(args, option);
        if (index < 0) return null;
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]) || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{option} requires a directory/file path.");
        if (Array.LastIndexOf(args, option) != index)
            throw new ArgumentException($"{option} may only be specified once.");
        return args[index + 1];
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }
}
